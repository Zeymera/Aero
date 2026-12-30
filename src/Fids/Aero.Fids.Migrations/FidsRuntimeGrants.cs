using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Aero.Fids.Migrations;

/// <summary>
/// Run after a tenant Fids database has been migrated, on the migrator connection: gives the Fids run time role
/// (<c>Tenancy:DatabaseUsers:Fids:Username</c>) only what the service needs. It never creates a role and grants no
/// right to change the schema. While the setting is empty nothing is done.
/// </summary>
internal static class FidsRuntimeGrants
{
    private const string _roleKey = "Tenancy:DatabaseUsers:Fids:Username";

    // The Fids tables are in identity, metadata and ops, their history in audits; only the migration history table is in public (it gets nothing, see below).
    private static readonly string[] _schemas = ["audits", "identity", "metadata", "ops"];

    // One DO block, safe to run again. The values arrive as the transaction settings aero.grant_*
    // (set_config below), never inside the SQL text, and every name is formatted with %I.
    private const string _grantSql = """
        DO $grants$
        DECLARE
            runtime_role text := current_setting('aero.grant_role');
            migrator     text := current_user;
            schema_name  text;
        BEGIN
            IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = runtime_role) THEN
                RAISE EXCEPTION 'The run time database role "%" does not exist. Create it first; the migrations only grant to it.', runtime_role;
            END IF;

            -- Connect to this database. (PostgreSQL also lets PUBLIC connect unless that is revoked.)
            EXECUTE format('GRANT CONNECT ON DATABASE %I TO %I', current_database(), runtime_role);

            FOREACH schema_name IN ARRAY string_to_array(current_setting('aero.grant_schemas'), ',') LOOP
                -- Use the schema. No CREATE on the schema, no DDL.
                EXECUTE format('GRANT USAGE ON SCHEMA %I TO %I', schema_name, runtime_role);

                IF schema_name = 'audits' THEN
                    -- The history tables are insert-only for the run time role: it reads and adds rows, and can never
                    -- change, delete or truncate them. The REVOKEs matter: a database granted full DML by an earlier run
                    -- (and the default privileges that run created) loses it here.
                    EXECUTE format('GRANT SELECT, INSERT ON ALL TABLES IN SCHEMA %I TO %I', schema_name, runtime_role);
                    EXECUTE format('REVOKE UPDATE, DELETE, TRUNCATE ON ALL TABLES IN SCHEMA %I FROM %I', schema_name, runtime_role);
                    -- Their identity columns need the sequences.
                    EXECUTE format('GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA %I TO %I', schema_name, runtime_role);

                    -- History tables that a later migration creates (as the migrator) are insert-only too.
                    EXECUTE format('ALTER DEFAULT PRIVILEGES FOR ROLE %I IN SCHEMA %I REVOKE UPDATE, DELETE, TRUNCATE ON TABLES FROM %I', migrator, schema_name, runtime_role);
                    EXECUTE format('ALTER DEFAULT PRIVILEGES FOR ROLE %I IN SCHEMA %I GRANT SELECT, INSERT ON TABLES TO %I', migrator, schema_name, runtime_role);
                    EXECUTE format('ALTER DEFAULT PRIVILEGES FOR ROLE %I IN SCHEMA %I GRANT USAGE, SELECT ON SEQUENCES TO %I', migrator, schema_name, runtime_role);
                ELSE
                    -- Read and write rows, use sequences. No TRUNCATE.
                    EXECUTE format('GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA %I TO %I', schema_name, runtime_role);
                    EXECUTE format('GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA %I TO %I', schema_name, runtime_role);

                    -- Tables and sequences that a later migration creates (as the migrator) get the same rights.
                    EXECUTE format('ALTER DEFAULT PRIVILEGES FOR ROLE %I IN SCHEMA %I GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO %I', migrator, schema_name, runtime_role);
                    EXECUTE format('ALTER DEFAULT PRIVILEGES FOR ROLE %I IN SCHEMA %I GRANT USAGE, SELECT ON SEQUENCES TO %I', migrator, schema_name, runtime_role);
                END IF;
            END LOOP;

            -- Only the migrator writes the migration history. The service never needs it, and the schema grant
            -- above covered it.
            EXECUTE format('REVOKE ALL ON TABLE %s FROM %I', current_setting('aero.grant_history')::regclass, runtime_role);
        END
        $grants$;
        """;

    public static async Task ApplyAsync(NpgsqlConnection connection, IConfiguration configuration, ILogger logger, CancellationToken ct)
    {
        var role = configuration[_roleKey];
        if (string.IsNullOrWhiteSpace(role))
        {
            logger.LogInformation("{Key} is empty; no grants for a run time role.", _roleKey);
            return;
        }

        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using (var settings = new NpgsqlCommand(
            "SELECT set_config('aero.grant_role', @role, true), set_config('aero.grant_schemas', @schemas, true), set_config('aero.grant_history', @history, true)",
            connection, transaction))
        {
            settings.Parameters.AddWithValue("role", role);
            settings.Parameters.AddWithValue("schemas", string.Join(',', _schemas));
            settings.Parameters.AddWithValue("history", "public.\"MigrationHistory\"");
            await settings.ExecuteNonQueryAsync(ct);
        }
        await using (var grants = new NpgsqlCommand(_grantSql, connection, transaction))
            await grants.ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);

        logger.LogInformation("Granted the run time role {Role} on database {Database}.", role, connection.Database);
    }
}
