using Aero.Flight.Application.Interfaces;
using Aero.Flight.Application.OpsFlights;
using Aero.Flight.Application.OpsFlights.Commands;
using Aero.Shared.Domain;
using Aero.Shared.Application.Tenancy;
using Aero.Shared.Contracts.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Quartz;

namespace Aero.Flight.Application.Scheduling;

[DisallowConcurrentExecution]
internal sealed class SeasonalFlightScheduleProcessorJob(
    IServiceScopeFactory scopeFactory, ITenantStore tenantStore, TimeProvider clock, ILogger<SeasonalFlightScheduleProcessorJob> logger)
    : IJob
{
    public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        var tenantId = context.MergedJobDataMap.GetString("tenantId")!;
        return TenantQuartzRunner.RunForTenantAsync(
            scopeFactory, tenantStore, logger, "Seasonal flight schedule processor", tenantId, ProcessForTenantAsync, cancellationToken);
    }

    private Task ProcessForTenantAsync(IServiceProvider sp, TenantInfo tenant, CancellationToken ct) =>
        ProcessAsync(sp.GetRequiredService<IFlightDbContext>(), sp.GetRequiredService<IFlightCreationService>(), tenant.Id, ct);

    internal async Task ProcessAsync(IFlightDbContext db, IFlightCreationService creationService, string tenantId, CancellationToken ct)
    {
        var zone = await LoadZoneAsync(db, tenantId, ct);
        var targetDate = ScheduleTime.LocalDate(clock.GetUtcNow(), zone).AddDays(1);

        var arrivalsCreated = await CreateArrivalsAsync(db, creationService, targetDate, zone, ct);
        var departuresCreated = await CreateDeparturesAsync(db, creationService, targetDate, zone, ct);

        logger.LogInformation(
            "Seasonal flight schedule processor created {ArrivalCount} arrival(s) and {DepartureCount} departure(s) for tenant {TenantId} on {Date}.",
            arrivalsCreated, departuresCreated, tenantId, targetDate);
    }

    // Like FlightDay: no setting means UTC, and an unknown or empty id also falls back to UTC (the flight date uses it too), here with a warning.
    private async Task<TimeZoneInfo> LoadZoneAsync(IFlightDbContext db, string tenantId, CancellationToken ct)
    {
        var id = await db.Query<AeroConfiguration>()
            .Where(c => c.ConfigurationName == FlightDay.TimeZoneConfigName)
            .Select(c => c.Value)
            .FirstOrDefaultAsync(ct);
        if (id is null)
            return TimeZoneInfo.Utc;
        if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone))
            return zone;

        logger.LogWarning("Tenant {TenantId} has an unknown time zone '{TimeZone}' in {Setting}; seasonal flights are generated in UTC.",
            tenantId, id, FlightDay.TimeZoneConfigName);
        return TimeZoneInfo.Utc;
    }

    private static DateTimeOffset DayStart(DateOnly date) => new(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    private static bool Covers(DateTimeOffset begin, DateTimeOffset end, DateOnly day) =>
        begin < DayStart(day).AddDays(1) && end >= DayStart(day);

    private async Task<int> CreateArrivalsAsync(
        IFlightDbContext db, IFlightCreationService creationService, DateOnly targetDate, TimeZoneInfo zone, CancellationToken ct)
    {
        var from = DayStart(targetDate.AddDays(-1));
        var to = DayStart(targetDate.AddDays(1));
        var candidates = await db.SeasonalFlightScheduleArrivalFlightSet
            .AsNoTracking()
            .Include(f => f.Season)
            .Where(f => f.PeriodBegin < to && f.PeriodEnd >= from && f.Season!.BeginDate < to && f.Season.EndDate >= from)
            .ToListAsync(ct);

        var created = 0;
        foreach (var candidate in candidates)
        {
            var opsDate = ScheduleTime.OperatingDate(targetDate, candidate.IsOverMidnight);
            if (!Covers(candidate.PeriodBegin, candidate.PeriodEnd, opsDate) || !Covers(candidate.Season!.BeginDate, candidate.Season.EndDate, opsDate)
                || !OperatesOn(candidate.OpsDays, ScheduleTime.IsoDayOfWeek(opsDate)))
                continue;

            if (!FlightNumberFormat.IsValid(candidate.FlightNumber))
            {
                logger.LogWarning("Seasonal schedule arrival {FlightNumber} skipped: the flight number is not valid.", candidate.FlightNumber);
                continue;
            }

            var time = ScheduleTime.FlightTime(targetDate, candidate.Sta, zone, logger);
            var input = new ArrivalFlightCreationInput(
                candidate.AirlineCode, candidate.FlightNumber, time, candidate.OriginAirportCode,
                PreviousAirportCode: candidate.PreviousAirportCode,
                CallSign: candidate.CallSign,
                AircraftTypeCode: candidate.AircraftTypeCode,
                Comment: candidate.Comment);

            // One already there for the day (an earlier run, or made by hand) is refused as a duplicate.
            var (outcome, _) = await creationService.CreateArrivalAsync(input, ct);
            if (outcome == CreateFlightOutcome.Created) created++;
        }

        return created;
    }

    private async Task<int> CreateDeparturesAsync(
        IFlightDbContext db, IFlightCreationService creationService, DateOnly targetDate, TimeZoneInfo zone, CancellationToken ct)
    {
        var from = DayStart(targetDate.AddDays(-1));
        var to = DayStart(targetDate.AddDays(1));
        var candidates = await db.SeasonalFlightScheduleDepartureFlightSet
            .AsNoTracking()
            .Include(f => f.Season)
            .Where(f => f.PeriodBegin < to && f.PeriodEnd >= from && f.Season!.BeginDate < to && f.Season.EndDate >= from)
            .ToListAsync(ct);

        var created = 0;
        foreach (var candidate in candidates)
        {
            var opsDate = ScheduleTime.OperatingDate(targetDate, candidate.IsOverMidnight);
            if (!Covers(candidate.PeriodBegin, candidate.PeriodEnd, opsDate) || !Covers(candidate.Season!.BeginDate, candidate.Season.EndDate, opsDate)
                || !OperatesOn(candidate.OpsDays, ScheduleTime.IsoDayOfWeek(opsDate)))
                continue;

            if (!FlightNumberFormat.IsValid(candidate.FlightNumber))
            {
                logger.LogWarning("Seasonal schedule departure {FlightNumber} skipped: the flight number is not valid.", candidate.FlightNumber);
                continue;
            }

            var time = ScheduleTime.FlightTime(targetDate, candidate.Std, zone, logger);
            var input = new DepartureFlightCreationInput(
                candidate.AirlineCode, candidate.FlightNumber, time, candidate.DestinationAirportCode,
                NextAirportCode: candidate.NextAirportCode,
                CallSign: candidate.CallSign,
                AircraftTypeCode: candidate.AircraftTypeCode,
                Comment: candidate.Comment);

            var (outcome, _) = await creationService.CreateDepartureAsync(input, ct);
            if (outcome == CreateFlightOutcome.Created) created++;
        }

        return created;
    }

    private static bool OperatesOn(string? opsDays, int isoDayOfWeek) =>
        opsDays is { Length: 7 } && opsDays[isoDayOfWeek - 1] == (char)('0' + isoDayOfWeek);
}
