using System.Text;
using Aero.Flight.Application.OpsFlights.Csv;
using Aero.Flight.Application.OpsFlights.Validators;
using Aero.Flight.Domain.Metadatas;
using Aero.Flight.Domain.Ops;
using Aero.Flight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Aero.Flight.Tests;

[Trait("Kind", "Postgres")]
public class FlightCsvImportPostgresTests
{
    private const string _header = "direction,airline,flight_number,scheduled,other_airport,registration\n";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static byte[] File(string rows) => Encoding.UTF8.GetBytes(_header + rows);

    private static FlightCsvImportService Importer(AeroFlightDbContext db) =>
        new(db, FlightServices.Creation(db), new ArrivalCreateRequestValidator(), new DepartureCreateRequestValidator(), Microsoft.Extensions.Logging.Abstractions.NullLogger<FlightCsvImportService>.Instance);

    private static async Task<AeroFlightDbContext> SeedAsync(PostgreSqlContainer container)
    {
        var connection = new NpgsqlConnectionStringBuilder(container.GetConnectionString()) { Options = "-c session_replication_role=replica" }.ConnectionString;
        var db = new AeroFlightDbContext(new DbContextOptionsBuilder<AeroFlightDbContext>()
            .UseNpgsql(connection, npgsql => npgsql.MigrationsAssembly("Aero.Flight.Migrations")).Options);
        await db.Database.MigrateAsync(Ct);
        await FlightServices.SeedAsync(db);
        var airline = Airline.Create("TK", "TK");
        airline.Update("THY", null, "Turkish", null, null, null);
        db.Add(airline);
        db.Add(Aircraft.Create("TC-ABC", "A320"));
        await db.SaveChangesAsync(Ct);
        return db;
    }

    private static async Task<PostgreSqlContainer> StartAsync()
    {
        try
        {
            Environment.SetEnvironmentVariable("TESTCONTAINERS_RYUK_DISABLED", "true");
            var container = new PostgreSqlBuilder("postgres:17-alpine").Build();
            await container.StartAsync(Ct);
            return container;
        }
        catch (Exception ex)
        {
            Assert.Skip("PostgreSQL container could not be started (is Docker running?): " + ex.Message);
            throw;
        }
    }

    private static async Task<int> CountAsync(AeroFlightDbContext db) =>
        await db.Query<ArrivalFlight>().CountAsync(Ct) + await db.Query<DepartureFlight>().CountAsync(Ct);

    [Fact]
    public async Task A_dry_run_reports_every_row_and_saves_nothing()
    {
        await using var container = await StartAsync();
        await using var db = await SeedAsync(container);

        var result = await Importer(db).ImportAsync(File(
            "A,TK,TK 100,2026-12-30 10:00,LHR,TC-ABC\nD,THY,101,30.12.2026 11:00,JFK,\nX,TK,TK 3,2026-12-30 12:00,LHR,\nA,ZZ,ZZ 9,2026-12-30 12:00,LHR,\nA,TK,TK 4,2026-12-30 12:00,NOWHERE,\nA,TK,TK 5,2026-12-30 12:00,LHR,TC-NOPE"),
            dryRun: true, allowErrors: false, Ct);

        var report = result.Report!;
        Assert.Equal(6, report.TotalRows);
        Assert.Equal(2, report.OkRows);
        Assert.Equal(4, report.ErrorRows);
        Assert.Equal(0, report.CreatedRows);
        Assert.False(report.Imported);
        Assert.All(report.Rows, r => Assert.Null(r.FlightId));
        Assert.Equal(["ok", "warning", "error", "error", "error", "error"], report.Rows.Select(r => r.Status));
        Assert.Contains("TK 101", report.Rows[1].Message);
        Assert.Contains("not a known airline", report.Rows[3].Message);
        Assert.Contains("not a known airport", report.Rows[4].Message);
        Assert.Contains("aircraft registry", report.Rows[5].Message);
        Assert.Equal(0, await CountAsync(db));
    }

    [Fact]
    public async Task Import_is_all_or_nothing_unless_errors_are_allowed()
    {
        await using var container = await StartAsync();
        await using var db = await SeedAsync(container);
        var rows = "A,TK,TK 100,2026-12-30 10:00,LHR,\nA,TK,TK 200,2026-12-30 12:00,NOWHERE,\nD,TK,TK 101,2026-12-30 11:00,JFK,TC-ABC";

        var refused = (await Importer(db).ImportAsync(File(rows), dryRun: false, allowErrors: false, Ct)).Report!;
        Assert.False(refused.Imported);
        Assert.Equal(0, refused.CreatedRows);
        Assert.Equal(0, await CountAsync(db));

        var partial = (await Importer(db).ImportAsync(File(rows), dryRun: false, allowErrors: true, Ct)).Report!;
        Assert.True(partial.Imported);
        Assert.Equal(2, partial.CreatedRows);
        Assert.Equal(1, partial.ErrorRows);
        Assert.Equal(["ok", "error", "ok"], partial.Rows.Select(r => r.Status));
        Assert.All(partial.Rows.Where(r => r.Status == "ok"), r => Assert.NotNull(r.FlightId));
        Assert.Equal(2, await CountAsync(db));
        var departure = await db.Query<DepartureFlight>().SingleAsync(Ct);
        Assert.Equal("TC-ABC", departure.AircraftCode);
        Assert.Equal("JFK", departure.NextAirportCode);
        Assert.Equal(new DateOnly(2026, 12, 30), departure.FlightDate);
    }

    [Fact]
    public async Task Local_times_of_the_tenant_zone_are_stored_as_utc_and_give_the_local_flight_date()
    {
        await using var container = await StartAsync();
        await using var db = await SeedAsync(container);
        await db.Database.ExecuteSqlRawAsync("INSERT INTO ops.\"AeroConfiguration\" (\"ConfigurationName\", \"Value\", \"ConfigType\", \"IsVisible\", \"IsUpdateable\", \"CreatedAt\", \"CreatedBy\") VALUES ('Display.TimeZone', 'Europe/Istanbul', 'string', true, true, now(), 'test')", Ct);

        var report = (await Importer(db).ImportAsync(File("A,TK,TK 100,2026-12-31 01:00,LHR,\nD,TK,TK 101,2026-12-30 10:00,JFK,"), dryRun: false, allowErrors: false, Ct)).Report!;

        Assert.True(report.Imported);
        var arrival = await db.Query<ArrivalFlight>().SingleAsync(Ct);
        Assert.Equal(new DateTimeOffset(2026, 12, 30, 22, 0, 0, TimeSpan.Zero), arrival.Sta);
        Assert.Equal(new DateOnly(2026, 12, 31), arrival.FlightDate);
        Assert.Equal(new DateTimeOffset(2026, 12, 30, 7, 0, 0, TimeSpan.Zero), (await db.Query<DepartureFlight>().SingleAsync(Ct)).Std);
    }

    [Fact]
    public async Task A_flight_that_exists_or_repeats_in_the_file_is_a_row_error_and_the_previous_airport_is_filled()
    {
        await using var container = await StartAsync();
        await using var db = await SeedAsync(container);
        var importer = Importer(db);
        Assert.True((await importer.ImportAsync(File("A,TK,TK 100,2026-12-30 10:00,LHR,"), dryRun: false, allowErrors: false, Ct)).Report!.Imported);

        var again = (await importer.ImportAsync(File(
            "A,TK,TK 100,2026-12-30 18:00,LHR,\nA,TK,TK 100,2026-12-31 10:00,LHR,\nA,TK,tk100,2026-12-31 11:00,LHR,"), dryRun: true, allowErrors: false, Ct)).Report!;

        Assert.Contains("already exists", again.Rows[0].Message);
        Assert.Equal("ok", again.Rows[1].Status);
        Assert.Contains("Duplicate of line 3", again.Rows[2].Message);
        var arrival = await db.Query<ArrivalFlight>().SingleAsync(Ct);
        Assert.Equal("LHR", arrival.PreviousAirportCode);
        Assert.Equal(1, await CountAsync(db));
    }

    [Fact]
    public async Task A_flight_number_with_a_one_character_code_is_an_error_row()
    {
        await using var container = await StartAsync();
        await using var db = await SeedAsync(container);

        var result = await Importer(db).ImportAsync(File(
            "A,TK,Y 75201,2026-12-30 10:00,LHR,\nA,TK,Y75202,2026-12-30 11:00,LHR,\nA,TK,TK 2563,2026-12-30 12:00,LHR,\nD,TK,TK 123456,2026-12-30 13:00,LHR,"),
            dryRun: true, allowErrors: false, Ct);

        var report = result.Report!;
        Assert.Equal(["error", "error", "ok", "error"], report.Rows.Select(r => r.Status));
        Assert.Contains("The code portion must be 2 to 3 characters.", report.Rows[0].Message);
        Assert.Contains("The code portion must be 2 to 3 characters.", report.Rows[1].Message);
    }
}
