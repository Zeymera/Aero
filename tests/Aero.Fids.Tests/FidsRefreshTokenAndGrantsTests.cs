extern alias MigrationsProject;

using Aero.Fids.Domain.Audit;
using Aero.Fids.Domain.Settings;
using Aero.Fids.Infrastructure.Persistence;
using Aero.Shared.Domain.Identity;
using Aero.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Testcontainers.PostgreSql;
using FidsRuntimeGrants = MigrationsProject::Aero.Fids.Migrations.FidsRuntimeGrants;

namespace Aero.Fids.Tests;

/// <summary>The RefreshTokenToIdentity migration on a real database, and the run time role of FidsRuntimeGrants (audits are insert-only).</summary>
public class FidsRefreshTokenAndGrantsTests
{
    private const string _beforeMove = "20261230120506_FidsAuditTables";
    private const string _role = "fids_runtime_test";
    private const string _rolePassword = "runtime-test-pw-1";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact(DisplayName = "RefreshTokenToIdentity keeps the rows, the foreign key, the indexes and the id sequence; Down puts the table back in public with the old names")]
    public async Task Refresh_token_table_moves_to_identity_and_back()
    {
        await using var container = await StartAsync();
        await using var db = CreateMigrationContext(container);
        var migrator = db.GetService<IMigrator>();

        await migrator.MigrateAsync(_beforeMove, Ct);
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO identity.\"User\" (\"Username\", \"PasswordHash\", \"IsActive\", \"CreatedAt\", \"CreatedBy\") VALUES ('alice', 'h', true, now(), 'test'); " +
            "INSERT INTO public.\"RefreshTokenSet\" (\"UserId\", \"TokenHash\", \"ExpiresAt\", \"CreatedAt\") SELECT \"Id\", 'hash-1', now() + interval '7 days', now() FROM identity.\"User\"; " +
            "INSERT INTO public.\"RefreshTokenSet\" (\"UserId\", \"TokenHash\", \"ExpiresAt\", \"CreatedAt\") SELECT \"Id\", 'hash-2', now() + interval '7 days', now() FROM identity.\"User\";", Ct);

        await migrator.MigrateAsync(null, Ct);

        Assert.Equal(["identity.RefreshToken_Id_seq"], await ListAsync(db, SequenceSql("identity.\"RefreshToken\"")));
        Assert.Equal(2, await ScalarAsync(db, "SELECT count(*) FROM identity.\"RefreshToken\""));
        Assert.Equal(0, await ScalarAsync(db, "SELECT count(*) FROM information_schema.tables WHERE table_name = 'RefreshTokenSet'"));
        Assert.Equal(["IX_RefreshToken_UserId", "PK_RefreshToken"],
            await ListAsync(db, "SELECT indexname FROM pg_indexes WHERE schemaname = 'identity' AND tablename = 'RefreshToken' ORDER BY 1"));
        Assert.Equal(["FK_RefreshToken_User_UserId"],
            await ListAsync(db, "SELECT conname FROM pg_constraint WHERE conrelid = 'identity.\"RefreshToken\"'::regclass AND contype = 'f'"));
        Assert.Equal(["MigrationHistory"],
            await ListAsync(db, "SELECT table_name FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE'"));

        // The foreign key works (a token of a missing user is refused) and the next id goes on after the two old rows.
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO identity.\"RefreshToken\" (\"UserId\", \"TokenHash\", \"ExpiresAt\", \"CreatedAt\") SELECT \"Id\", 'hash-3', now(), now() FROM identity.\"User\"", Ct);
        await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(
            "INSERT INTO identity.\"RefreshToken\" (\"UserId\", \"TokenHash\", \"ExpiresAt\", \"CreatedAt\") VALUES (999, 'x', now(), now())", Ct));
        Assert.Equal(3, await ScalarAsync(db, "SELECT max(\"Id\") FROM identity.\"RefreshToken\""));
        Assert.False(db.Database.HasPendingModelChanges());

        // Down: back in public with the old names, rows kept.
        await db.Database.CloseConnectionAsync();
        await migrator.MigrateAsync(_beforeMove, Ct);
        Assert.Equal(3, await ScalarAsync(db, "SELECT count(*) FROM public.\"RefreshTokenSet\""));
        Assert.Equal(["public.RefreshTokenSet_Id_seq"], await ListAsync(db, SequenceSql("public.\"RefreshTokenSet\"")));
        Assert.Equal(["IX_RefreshTokenSet_UserId", "PK_RefreshTokenSet"],
            await ListAsync(db, "SELECT indexname FROM pg_indexes WHERE schemaname = 'public' AND tablename = 'RefreshTokenSet' ORDER BY 1"));
        Assert.Equal(["FK_RefreshTokenSet_User_UserId"],
            await ListAsync(db, "SELECT conname FROM pg_constraint WHERE conrelid = 'public.\"RefreshTokenSet\"'::regclass AND contype = 'f'"));

        // And up again.
        await db.Database.CloseConnectionAsync();
        await migrator.MigrateAsync(null, Ct);
        Assert.Equal(3, await ScalarAsync(db, "SELECT count(*) FROM identity.\"RefreshToken\""));
        Assert.Equal(["identity.RefreshToken_Id_seq"], await ListAsync(db, SequenceSql("identity.\"RefreshToken\"")));
    }

    [Fact(DisplayName = "The run time role reads, writes and deletes in identity, metadata and ops, can only select and insert in audits (also after an old full grant), and gets that on new audit tables too")]
    public async Task Runtime_role_has_insert_only_audits()
    {
        await using var container = await StartAsync();
        await using (var db = CreateMigrationContext(container))
            await db.Database.MigrateAsync(Ct);

        await using var admin = new NpgsqlConnection(container.GetConnectionString());
        await admin.OpenAsync(Ct);
        await ExecAsync(admin, $"CREATE ROLE {_role} LOGIN PASSWORD '{_rolePassword}' NOSUPERUSER NOCREATEDB NOCREATEROLE");

        // An existing database: an earlier run granted full DML on every schema, with default privileges.
        await ExecAsync(admin,
            $"GRANT USAGE ON SCHEMA audits, identity, metadata, ops TO {_role}; " +
            $"GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA audits, identity, metadata, ops TO {_role}; " +
            $"GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA audits, identity, metadata, ops TO {_role}; " +
            $"ALTER DEFAULT PRIVILEGES IN SCHEMA audits GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO {_role}");

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Tenancy:DatabaseUsers:Fids:Username"] = _role }).Build();
        await FidsRuntimeGrants.ApplyAsync(admin, configuration, NullLogger.Instance, Ct);
        await FidsRuntimeGrants.ApplyAsync(admin, configuration, NullLogger.Instance, Ct); // safe to run again

        // A history table made by a later migration, as the migrator, after the grants.
        await ExecAsync(admin, "CREATE TABLE audits.\"LaterAudit\" (\"Id\" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, \"Note\" text)");
        await FidsRuntimeGrants.ApplyAsync(admin, configuration, NullLogger.Instance, Ct);

        foreach (var (table, privilege, expected) in new[]
        {
            ("audits.\"LaterAudit\"", "SELECT", true), ("audits.\"LaterAudit\"", "INSERT", true),
            ("audits.\"LaterAudit\"", "UPDATE", false), ("audits.\"LaterAudit\"", "DELETE", false), ("audits.\"LaterAudit\"", "TRUNCATE", false),
            ("audits.\"FidsSettingAudit\"", "UPDATE", false), ("audits.\"FidsSettingAudit\"", "DELETE", false), ("audits.\"FidsSettingAudit\"", "TRUNCATE", false),
            ("identity.\"RefreshToken\"", "UPDATE", true), ("identity.\"RefreshToken\"", "DELETE", true), ("identity.\"RefreshToken\"", "TRUNCATE", false),
            ("public.\"MigrationHistory\"", "SELECT", false),
        })
        {
            Assert.Equal(expected, (bool)(await ScalarObjectAsync(admin, $"SELECT has_table_privilege('{_role}', '{table}', '{privilege}')"))!);
        }
        Assert.False((bool)(await ScalarObjectAsync(admin, $"SELECT has_schema_privilege('{_role}', 'audits', 'CREATE')"))!);

        // The app's own context, as the restricted role, with the audit interceptor.
        var runtimeConnection = new NpgsqlConnectionStringBuilder(container.GetConnectionString())
        { Username = _role, Password = _rolePassword, Pooling = false }.ConnectionString;
        await using (var app = FidsDbContextFactory.Create(runtimeConnection))
        {
            var setting = FidsSetting.Create("Display.Test", "1");
            app.Add(setting);
            using (AuditUser.Use("role-test"))
                await app.SaveChangesAsync(Ct);
            setting.UpdateValue("2");
            using (AuditUser.Use("role-test"))
                await app.SaveChangesAsync(Ct);
            app.Remove(setting);
            using (AuditUser.Use("role-test"))
                await app.SaveChangesAsync(Ct);
            Assert.Equal(["Added", "Modified", "Deleted"],
                (await app.Set<FidsSettingAudit>().AsNoTracking().OrderBy(a => a.Id).Select(a => a.Action).ToListAsync(Ct)));

            // The login and refresh flow on the token table in identity.
            var user = User.Create("login-user", "HASH");
            app.Add(user);
            await app.SaveChangesAsync(Ct);
            app.Set<RefreshToken>().Add(RefreshToken.Create(user.Id, "token-hash", DateTime.UtcNow.AddDays(1)));
            await app.SaveChangesAsync(Ct);
            Assert.Equal(1, await app.Set<RefreshToken>().Where(t => t.TokenHash == "token-hash" && t.RevokedAt == null)
                .ExecuteUpdateAsync(t => t.SetProperty(x => x.RevokedAt, DateTime.UtcNow), Ct));
            Assert.NotNull(await app.Set<RefreshToken>().AsNoTracking().Select(t => t.RevokedAt).SingleAsync(Ct));
        }

        await using var runtime = new NpgsqlConnection(runtimeConnection);
        await runtime.OpenAsync(Ct);
        foreach (var sql in new[]
        {
            "UPDATE audits.\"FidsSettingAudit\" SET \"Action\" = 'x'",
            "DELETE FROM audits.\"FidsSettingAudit\"",
            "TRUNCATE audits.\"FidsSettingAudit\"",
            "UPDATE audits.\"LaterAudit\" SET \"Note\" = 'x'",
            "DELETE FROM audits.\"LaterAudit\"",
        })
        {
            var ex = await Assert.ThrowsAsync<PostgresException>(() => ExecAsync(runtime, sql));
            Assert.Equal("42501", ex.SqlState);
        }
        await ExecAsync(runtime, "INSERT INTO audits.\"LaterAudit\" (\"Note\") VALUES ('ok')");
        Assert.Equal(1, (long)(await ScalarObjectAsync(runtime, "SELECT count(*) FROM audits.\"LaterAudit\""))!);
    }

    private static async Task ExecAsync(NpgsqlConnection connection, string sql)
    {
        await using var cmd = new NpgsqlCommand(sql, connection);
        await cmd.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<object?> ScalarObjectAsync(NpgsqlConnection connection, string sql)
    {
        await using var cmd = new NpgsqlCommand(sql, connection);
        return await cmd.ExecuteScalarAsync(Ct);
    }

    private static async Task<long> ScalarAsync(FidsDbContext db, string sql)
    {
        await db.Database.OpenConnectionAsync(Ct);
        await using var cmd = db.Database.GetDbConnection().CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(Ct));
    }

    // The schema-qualified name of the sequence behind the Id column.
    private static string SequenceSql(string table) =>
        $"SELECT n.nspname || '.' || c.relname FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE c.oid = pg_get_serial_sequence('{table}', 'Id')::regclass::oid";

    private static async Task<List<string>> ListAsync(FidsDbContext db, string sql)
    {
        await db.Database.OpenConnectionAsync(Ct);
        await using var cmd = db.Database.GetDbConnection().CreateCommand();
        cmd.CommandText = sql;
        var result = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
            result.Add(reader.GetString(0));
        return result;
    }

    private static FidsDbContext CreateMigrationContext(PostgreSqlContainer container) =>
        new(new DbContextOptionsBuilder<FidsDbContext>()
            .UseNpgsql(container.GetConnectionString(), npgsql => npgsql.MigrationsAssembly("Aero.Fids.Migrations").MigrationsHistoryTable("MigrationHistory")).Options);

    private static async Task<PostgreSqlContainer> StartAsync()
    {
        try
        {
            Environment.SetEnvironmentVariable("TESTCONTAINERS_RYUK_DISABLED", "true");
            var container = new PostgreSqlBuilder("postgres:17-alpine").WithPassword(Guid.NewGuid().ToString("N")).Build();
            await container.StartAsync(Ct);
            return container;
        }
        catch (Exception ex)
        {
            Assert.Skip("PostgreSQL container could not be started (is Docker running?): " + ex.Message);
            throw;
        }
    }
}
