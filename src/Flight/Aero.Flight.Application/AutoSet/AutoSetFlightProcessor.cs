using Aero.Flight.Application.Interfaces;
using Aero.Flight.Application.OpsFlights.Commands;
using Aero.Flight.Application.OpsFlights.Resources;
using Aero.Flight.Domain.Metadatas;
using Aero.Flight.Domain.Ops;
using Aero.Shared.Application.Managers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Aero.Flight.Application.SmallAirport;

// Small airport mode, the time driven part: touchdown from on block, take-off from off block and the statuses from the times. The arrival half runs only with
// SmallAirport.AutoTouchdown.Enabled, the departure half only with SmallAirport.AutoTakeOff.Enabled. A system actor with no
// billing rights; every status change goes through FlightStatusPolicy and a refused one is skipped with a warning.
public sealed class SmallAirportFlightProcessor(
    IFlightDbContext db, IAeroConfigManager config, IResourceAutoCloseService autoClose, TimeProvider clock, ILogger<SmallAirportFlightProcessor> logger)
{
    private static readonly string[] _arrivalOpen =
        [FlightStatusCodes.Scheduled, FlightStatusCodes.Estimated, FlightStatusCodes.Airborne, FlightStatusCodes.Landed, FlightStatusCodes.OnBlock];

    private static readonly string[] _departureOpen =
        [FlightStatusCodes.Scheduled, FlightStatusCodes.Estimated, FlightStatusCodes.OffBlock, FlightStatusCodes.Airborne];

    public async Task<int> ProcessAsync(CancellationToken ct)
    {
        var settings = await SmallAirportSettings.LoadAsync(config, ct);
        if (!settings.Enabled)
            return 0;

        var now = clock.GetUtcNow();
        var locked = await db.Query<FlightStatus>().AsNoTracking().Where(s => !s.IsUpdatable).Select(s => s.Code).ToListAsync(ct);

        var changed = 0;
        var arrivals = !settings.AutoTouchdown ? [] : await db.ArrivalFlightSet
            .Where(f => _arrivalOpen.Contains(f.Status) && (f.TouchDown != null || f.OnBlock != null))
            .ToListAsync(ct);
        foreach (var flight in arrivals.Where(f => !locked.Contains(f.Status)))
        {
            if (!ApplyArrival(flight, settings, now))
                continue;
            await autoClose.CloseAllIfCompletedAsync(flight, ct);
            changed += await SaveAsync(flight, ct);
        }

        var departures = !settings.AutoTakeOff ? [] : await db.DepartureFlightSet
            .Where(f => _departureOpen.Contains(f.Status) && (f.OffBlock != null || f.TakeOff != null))
            .ToListAsync(ct);
        foreach (var flight in departures.Where(f => !locked.Contains(f.Status)))
        {
            if (!ApplyDeparture(flight, settings, now))
                continue;
            await autoClose.CloseAllIfCompletedAsync(flight, ct);
            changed += await SaveAsync(flight, ct);
        }

        return changed;
    }

    private bool ApplyArrival(ArrivalFlight flight, SmallAirportSettings settings, DateTimeOffset now)
    {
        var changed = SmallAirportRules.FillTouchdown(flight, settings);
        if (flight.TouchDown is not null && TryMove(flight, FlightStatusCodes.Landed, [FlightStatusCodes.Scheduled, FlightStatusCodes.Estimated, FlightStatusCodes.Airborne]))
            changed = true;
        if (flight.OnBlock is not null && TryMove(flight, FlightStatusCodes.OnBlock, [FlightStatusCodes.Scheduled, FlightStatusCodes.Estimated, FlightStatusCodes.Airborne, FlightStatusCodes.Landed]))
            changed = true;
        if (flight.OnBlock is { } onBlock && now >= onBlock.AddMinutes(settings.CompleteArrivalAfterOnBlockMinutes)
            && TryMove(flight, FlightStatusCodes.Completed, [FlightStatusCodes.Landed, FlightStatusCodes.OnBlock]))
            changed = true;
        return changed;
    }

    private bool ApplyDeparture(DepartureFlight flight, SmallAirportSettings settings, DateTimeOffset now)
    {
        var changed = false;
        if (flight.TakeOff is null && flight.OffBlock is { } offBlock && now >= offBlock.AddMinutes(settings.DepartureTakeOffAfterOffBlockMinutes))
        {
            var takeOff = offBlock.AddMinutes(settings.DepartureTakeOffAfterOffBlockMinutes);
            flight.RecordTakeOff(takeOff);
            logger.LogInformation("Small airport mode: departure {Flight} take-off set to {TakeOff} from off block {OffBlock}.", flight.FlightNumber, takeOff, offBlock);
            changed = true;
        }

        if (flight.TakeOff is not null && TryMove(flight, FlightStatusCodes.Airborne, [FlightStatusCodes.Scheduled, FlightStatusCodes.Estimated, FlightStatusCodes.OffBlock]))
            changed = true;
        if (flight.TakeOff is { } takeOffTime && now >= takeOffTime.AddMinutes(settings.CompleteDepartureAfterTakeOffMinutes)
            && TryMove(flight, FlightStatusCodes.Completed, [FlightStatusCodes.Airborne]))
            changed = true;
        return changed;
    }

    // Moves only forward from one of the given statuses, never backward, and only when the shared policy agrees.
    private bool TryMove(OpsFlight flight, string to, string[] from)
    {
        if (!from.Contains(flight.Status))
            return false;

        var decision = FlightStatusPolicy.Check(flight is ArrivalFlight, flight.Status, to, StatusRights.None);
        if (!decision.IsAllowed)
        {
            logger.LogWarning("Small airport mode: flight {FlightId} {Flight} status change {From} to {To} skipped. {Reason}",
                flight.Id, flight.FlightNumber, flight.Status, to, decision.Reason);
            return false;
        }

        logger.LogInformation("Small airport mode: flight {FlightId} {Flight} status {From} to {To} from its times.", flight.Id, flight.FlightNumber, flight.Status, to);
        UpdateFlightSteps.ApplyStatus(flight, to);
        return true;
    }

    private async Task<int> SaveAsync(OpsFlight flight, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return 1;
        }
        catch (BilledFlightException ex)
        {
            logger.LogWarning("Small airport mode: flight {FlightId} {Flight} left alone. {Reason}", flight.Id, flight.FlightNumber, ex.Message);
            db.Entry(flight).State = EntityState.Detached;
            return 0;
        }
    }
}
