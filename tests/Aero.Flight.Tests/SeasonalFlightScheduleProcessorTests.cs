using Aero.Flight.Application.OpsFlights;
using Aero.Flight.Application.OpsFlights.Commands;
using Aero.Flight.Application.Scheduling;
using Aero.Flight.Domain.SeasonalFlightSchedules;
using Aero.Flight.Infrastructure.Persistence;
using Aero.Shared.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Aero.Flight.Tests;

public class SeasonalFlightScheduleProcessorTests
{
    private const string _allDays = "1234567";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class Recorder : IFlightCreationService
    {
        public List<ArrivalFlightCreationInput> Arrivals { get; } = [];
        public List<DepartureFlightCreationInput> Departures { get; } = [];

        public Task<(CreateFlightOutcome Outcome, Aero.Flight.Domain.Ops.ArrivalFlight? Flight)> CreateArrivalAsync(ArrivalFlightCreationInput input, CancellationToken ct)
        {
            Arrivals.Add(input);
            return Task.FromResult<(CreateFlightOutcome, Aero.Flight.Domain.Ops.ArrivalFlight?)>((CreateFlightOutcome.Created, null));
        }

        public Task<(CreateFlightOutcome Outcome, Aero.Flight.Domain.Ops.DepartureFlight? Flight)> CreateDepartureAsync(DepartureFlightCreationInput input, CancellationToken ct)
        {
            Departures.Add(input);
            return Task.FromResult<(CreateFlightOutcome, Aero.Flight.Domain.Ops.DepartureFlight?)>((CreateFlightOutcome.Created, null));
        }
    }

    private sealed class ListLogger : ILogger<SeasonalFlightScheduleProcessorJob>
    {
        public List<string> Warnings { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
                Warnings.Add(formatter(state, exception));
        }
    }

    private static DateTimeOffset Utc(int y, int m, int d, int h = 0, int min = 0) => new(y, m, d, h, min, 0, TimeSpan.Zero);

    private static async Task<AeroFlightDbContext> DbAsync(string? zoneId)
    {
        var db = new AeroFlightDbContext(new DbContextOptionsBuilder<AeroFlightDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Add(ScheduleSeason.Create("S26", Utc(2026, 1, 1), Utc(2027, 12, 31)));
        if (zoneId is not null)
            db.Add(AeroConfiguration.Create(FlightDay.TimeZoneConfigName, zoneId, "string"));
        await db.SaveChangesAsync(Ct);
        return db;
    }

    private static async Task<DepartureFlightCreationInput[]> RunDepartureAsync(
        string? zoneId, DateTimeOffset now, DateTimeOffset std, string opsDays = _allDays, bool overMidnight = false, ListLogger? logger = null, string flightNumber = "TK 100")
    {
        await using var db = await DbAsync(zoneId);
        var flight = SeasonalFlightScheduleDepartureFlight.Create("S26", "TK", flightNumber, std, Utc(2026, 1, 1), Utc(2027, 12, 31), "LHR", "I");
        flight.UpdateOperationalDays(opsDays, 0, overMidnight);
        db.Add(flight);
        await db.SaveChangesAsync(Ct);
        var recorder = new Recorder();
        await new SeasonalFlightScheduleProcessorJob(null!, null!, new FixedClock(now), logger ?? new ListLogger()).ProcessAsync(db, recorder, "t", Ct);
        return [.. recorder.Departures];
    }

    [Theory]
    [InlineData("Europe/London", 2026, 12, 14, 23, 30, 2026, 12, 15)]
    [InlineData("Europe/London", 2026, 12, 15, 0, 30, 2026, 12, 16)]
    [InlineData("Europe/Istanbul", 2026, 12, 14, 22, 30, 2026, 12, 16)]
    [InlineData("Europe/Istanbul", 2026, 12, 14, 20, 30, 2026, 12, 15)]
    [InlineData("America/New_York", 2026, 12, 15, 0, 30, 2026, 12, 15)]
    [InlineData("America/New_York", 2026, 12, 15, 4, 30, 2026, 12, 15)]
    [InlineData("America/New_York", 2026, 12, 15, 5, 30, 2026, 12, 16)]
    public void The_target_day_is_tomorrow_at_the_airport(string zone, int y, int m, int d, int h, int min, int ty, int tm, int td)
    {
        var date = ScheduleTime.LocalDate(Utc(y, m, d, h, min), TimeZoneInfo.FindSystemTimeZoneById(zone)).AddDays(1);
        Assert.Equal(new DateOnly(ty, tm, td), date);
    }

    [Fact]
    public async Task Flight_date_follows_the_local_day_when_utc_is_still_the_day_before()
    {
        // 22:30 UTC on Monday 14 Dec is 01:30 Tuesday in Istanbul: tomorrow there is Wednesday 16 Dec.
        var made = await RunDepartureAsync("Europe/Istanbul", Utc(2026, 12, 14, 22, 30), Utc(2026, 1, 1, 10, 0));
        Assert.Equal(Utc(2026, 12, 16, 7, 0), Assert.Single(made).Std);
    }

    [Fact]
    public async Task Flight_date_follows_the_local_day_when_utc_is_already_the_next_day()
    {
        // 00:30 UTC on Tuesday 15 Dec is 19:30 Monday in New York: tomorrow there is Tuesday 15 Dec, 10:00 local = 15:00 UTC.
        var made = await RunDepartureAsync("America/New_York", Utc(2026, 12, 15, 0, 30), Utc(2026, 1, 1, 10, 0));
        Assert.Equal(Utc(2026, 12, 15, 15, 0), Assert.Single(made).Std);
    }

    [Fact]
    public async Task Weekday_is_the_local_target_weekday()
    {
        var monday = "1000000";
        // Sunday 13 Dec 12:00 UTC: tomorrow is Monday in London.
        Assert.Single(await RunDepartureAsync("Europe/London", Utc(2026, 12, 13, 12, 0), Utc(2026, 1, 1, 10, 0), monday));
        // Monday 14 Dec 23:30 UTC: tomorrow is Tuesday, no flight (a UTC date of 15 Dec would be the same here).
        Assert.Empty(await RunDepartureAsync("Europe/London", Utc(2026, 12, 14, 23, 30), Utc(2026, 1, 1, 10, 0), monday));
        // Sunday 13 Dec 22:30 UTC is already Monday 01:30 in Istanbul: tomorrow is Tuesday there, so no Monday flight.
        Assert.Empty(await RunDepartureAsync("Europe/Istanbul", Utc(2026, 12, 13, 22, 30), Utc(2026, 1, 1, 10, 0), monday));
    }

    [Fact]
    public async Task Winter_template_gives_summer_flight_at_summer_offset()
    {
        var winter = new DateTimeOffset(2026, 1, 10, 10, 0, 0, TimeSpan.FromHours(1));
        var made = await RunDepartureAsync("Europe/Berlin", Utc(2026, 6, 30, 12, 0), winter);
        Assert.Equal(Utc(2026, 7, 1, 8, 0), Assert.Single(made).Std);
        Assert.Equal(TimeSpan.FromHours(2), made[0].Std.Offset);
    }

    [Fact]
    public async Task Summer_template_gives_winter_flight_at_winter_offset()
    {
        var summer = new DateTimeOffset(2026, 7, 10, 10, 0, 0, TimeSpan.FromHours(2));
        var made = await RunDepartureAsync("Europe/Berlin", Utc(2026, 11, 30, 12, 0), summer);
        Assert.Equal(Utc(2026, 12, 1, 9, 0), Assert.Single(made).Std);
    }

    [Fact]
    public async Task Editor_template_with_a_zero_offset_is_the_local_clock()
    {
        var made = await RunDepartureAsync("Europe/London", Utc(2026, 6, 30, 12, 0), Utc(2026, 1, 10, 10, 0));
        Assert.Equal(Utc(2026, 7, 1, 9, 0), Assert.Single(made).Std);
    }

    [Fact]
    public async Task Istanbul_keeps_its_fixed_offset_all_year()
    {
        var winter = Assert.Single(await RunDepartureAsync("Europe/Istanbul", Utc(2026, 12, 1, 12, 0), Utc(2026, 1, 1, 10, 0))).Std;
        var summer = Assert.Single(await RunDepartureAsync("Europe/Istanbul", Utc(2026, 7, 1, 12, 0), Utc(2026, 1, 1, 10, 0))).Std;
        Assert.Equal(7, winter.UtcDateTime.Hour);
        Assert.Equal(7, summer.UtcDateTime.Hour);
    }

    [Fact]
    public async Task Time_in_the_spring_forward_gap_moves_to_the_first_valid_time_and_warns()
    {
        var logger = new ListLogger();
        // Berlin 28 Mar 2027: 02:00 jumps to 03:00, so 02:30 does not exist.
        var made = await RunDepartureAsync("Europe/Berlin", Utc(2027, 3, 27, 12, 0), Utc(2027, 1, 1, 2, 30), logger: logger);
        Assert.Equal(Utc(2027, 3, 28, 1, 0), Assert.Single(made).Std);
        Assert.Single(logger.Warnings);
    }

    [Fact]
    public async Task Ambiguous_autumn_time_takes_the_first_daylight_occurrence()
    {
        // Berlin 25 Oct 2026: 02:30 happens at +02:00 and again at +01:00.
        var made = await RunDepartureAsync("Europe/Berlin", Utc(2026, 10, 24, 12, 0), Utc(2026, 1, 1, 2, 30));
        Assert.Equal(Utc(2026, 10, 25, 0, 30), Assert.Single(made).Std);
    }

    [Fact]
    public async Task Over_midnight_line_operates_the_day_before_and_flies_on_the_target_day()
    {
        var monday = "1000000";
        // Target Tuesday 15 Dec (run Monday 14 Dec): the Monday line with the flag flies on Tuesday.
        var made = await RunDepartureAsync("Europe/London", Utc(2026, 12, 14, 12, 0), Utc(2026, 1, 1, 1, 0), monday, overMidnight: true);
        Assert.Equal(Utc(2026, 12, 15, 1, 0), Assert.Single(made).Std);
        // Target Monday 14 Dec: the same line has nothing, its operating day would be Sunday.
        Assert.Empty(await RunDepartureAsync("Europe/London", Utc(2026, 12, 13, 12, 0), Utc(2026, 1, 1, 1, 0), monday, overMidnight: true));
        // Without the flag the same line flies on Monday and not on Tuesday.
        Assert.Empty(await RunDepartureAsync("Europe/London", Utc(2026, 12, 14, 12, 0), Utc(2026, 1, 1, 1, 0), monday));
    }

    [Fact]
    public async Task Unknown_or_empty_zone_falls_back_to_utc_with_one_warning()
    {
        foreach (var zone in new[] { "Mars/Olympus", string.Empty })
        {
            var logger = new ListLogger();
            var made = await RunDepartureAsync(zone, Utc(2026, 7, 1, 12, 0), Utc(2026, 1, 1, 10, 0), logger: logger);
            Assert.Equal(Utc(2026, 7, 2, 10, 0), Assert.Single(made).Std);
            Assert.Single(logger.Warnings);
        }
    }

    [Fact]
    public async Task Missing_zone_setting_is_utc_without_warning()
    {
        var logger = new ListLogger();
        var made = await RunDepartureAsync(null, Utc(2026, 7, 1, 12, 0), Utc(2026, 1, 1, 10, 0), logger: logger);
        Assert.Equal(Utc(2026, 7, 2, 10, 0), Assert.Single(made).Std);
        Assert.Empty(logger.Warnings);
    }

    [Fact]
    public async Task Arrival_uses_the_same_local_time_rules()
    {
        await using var db = await DbAsync("Europe/Berlin");
        var flight = SeasonalFlightScheduleArrivalFlight.Create("S26", "TK", "TK 101", new DateTimeOffset(2026, 1, 10, 10, 0, 0, TimeSpan.FromHours(1)),
            Utc(2026, 1, 1), Utc(2027, 12, 31), "LHR", "I");
        flight.UpdateOperationalDays(_allDays, 0);
        db.Add(flight);
        await db.SaveChangesAsync(Ct);
        var recorder = new Recorder();
        await new SeasonalFlightScheduleProcessorJob(null!, null!, new FixedClock(Utc(2026, 6, 30, 12, 0)), NullLogger<SeasonalFlightScheduleProcessorJob>.Instance)
            .ProcessAsync(db, recorder, "t", Ct);
        Assert.Equal(Utc(2026, 7, 1, 8, 0), Assert.Single(recorder.Arrivals).Sta);
    }

    [Fact]
    public async Task A_line_with_a_rule_breaking_flight_number_is_skipped_with_a_warning()
    {
        var logger = new ListLogger();

        var made = await RunDepartureAsync("Europe/Istanbul", Utc(2026, 12, 14, 22, 30), Utc(2026, 1, 1, 10, 0), logger: logger, flightNumber: "Y 75201");

        Assert.Empty(made);
        Assert.Contains("not valid", Assert.Single(logger.Warnings));
    }
}
