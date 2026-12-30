using Aero.Flight.Application.Interfaces;
using Aero.Flight.Application.OpsFlights.InboundProcessors;
using Aero.Flight.Application.OpsFlights.Queries;
using Aero.Flight.Application.OpsFlights.Resources;
using Aero.Flight.Application.Rules;
using Aero.Flight.Application.AutoSet;
using Aero.Shared.Application.Managers;
using Aero.Flight.Contracts.Inbound;
using Aero.Flight.Contracts.Requests.Flights;
using Aero.Flight.Domain.Metadatas;
using Aero.Flight.Domain.Ops;
using Aero.Flight.Domain.Rules;
using Aero.Flight.Application.OpsFlights.Validators;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Aero.Flight.Application.OpsFlights.Commands;

// Single place every flight-update source funnels through — Replace (full) and Patch (sparse) share the same rules/save/auto-link tail.
public interface IFlightUpdateService
{
    Task<UpdateFlightResult> ReplaceArrivalAsync(long id, UpdateArrivalFlightRequest request, CancellationToken ct);
    Task<UpdateFlightResult> ReplaceDepartureAsync(long id, UpdateDepartureFlightRequest request, CancellationToken ct);
    Task PatchArrivalAsync(ArrivalFlight flight, ArrivalFlightUpdated message, CancellationToken ct);
    Task PatchDepartureAsync(DepartureFlight flight, DepartureFlightUpdated message, CancellationToken ct);
}

public sealed class FlightUpdateService(
    IFlightDbContext db, IRuleEngine ruleEngine, IFlightCountryTypeResolver countryTypeResolver, IFlightAutoLinker autoLinker,
    IResourceAutoCloseService resourceAutoClose, TimeProvider? clock = null, ILogger<FlightUpdateService>? logger = null,
    IStatusRightsProvider? rightsProvider = null, IAeroConfigManager? config = null)
    : IFlightUpdateService
{
    public async Task<UpdateFlightResult> ReplaceArrivalAsync(long id, UpdateArrivalFlightRequest request, CancellationToken ct)
    {
        var flight = await db.Query<ArrivalFlight>().FirstOrDefaultAsync(f => f.Id == id, ct);
        if (flight is null)
            return new UpdateFlightResult(UpdateFlightOutcome.NotFound, null);

        var r = request with { FlightNumber = FlightNumberFormat.Normalize(request.FlightNumber) };
        var newTouchDown = r.ClearTouchDown ? null : r.TouchDown ?? flight.TouchDown;
        var newOnBlock = r.ClearOnBlock ? null : r.OnBlock ?? flight.OnBlock;
        if (flight.DepartureFlightId is { } departureId
            && await db.Query<DepartureFlight>().AsNoTracking().FirstOrDefaultAsync(f => f.Id == departureId, ct) is { } linkedDeparture
            && FlightTimeRules.Rotation(r.Sta, FlightTimeRules.ArrivalRecorded(newTouchDown, newOnBlock), linkedDeparture.Std, FlightTimeRules.DepartureRecorded(linkedDeparture.OffBlock, linkedDeparture.TakeOff)) is { } arrivalError)
            return new UpdateFlightResult(UpdateFlightOutcome.InvalidTimes, null, arrivalError);

        var day = await FlightDay.LoadAsync(db, ct);
        var rescheduled = flight.Sta != r.Sta;
        var flightDate = rescheduled ? day.Of(r.Sta) : flight.FlightDate;
        var identityChanged = flightDate != flight.FlightDate || FlightDay.NumberKey(flight.FlightNumber) != FlightDay.NumberKey(r.FlightNumber);
        Task<bool> IsTaken() => FlightDay.IsTakenAsync<ArrivalFlight>(db, r.FlightNumber, flightDate, id, ct);
        if (identityChanged && await IsTaken())
            return new UpdateFlightResult(UpdateFlightOutcome.DuplicateFlight, null);

        if (r.AirlineCode is { } airline && !await UpdateFlightSteps.TryApplyAirlineAsync(db, flight, airline, ct))
            return new UpdateFlightResult(UpdateFlightOutcome.UnknownAirline, null);

        UpdateFlightSteps.ApplyFlightNumber(flight, r.FlightNumber);
        FlightStatusChanges.Apply(flight, r.StatusCode, await RightsAsync(ct));
        if (rescheduled)
        {
            flight.UpdateSta(r.Sta);
            flight.SetFlightDate(flightDate);
        }
        flight.UpdateOrigin(r.OriginAirportCode, r.DivertAirportCode, r.PreviousAirportCode);

        var previousAircraftCode = flight.AircraftCode;
        UpdateFlightSteps.ApplyCommonFields(flight,
            new CommonFlightUpdateFields(r.CallSign, r.CodeshareNumber, r.FlightTypeCode, r.AircraftCode, r.AircraftTypeCode,
                r.OperatingAirlineCode, r.TerminalCode, r.ParkPositionCode, r.HandlingAgentCode, r.Comment,
                r.PaxTotal, r.PaxTransit, r.PaxAssistanceRequired, r.Pax1, r.Pax2, r.Pax3, r.CrewNumber, r.CrewCockpit,
                r.BaggageWeight, r.BaggageTotal, r.CargoWeight, r.MailWeight, r.TotalWeight, r.EquipmentWeight, r.CabinLuggage));
        flight.UpdateEta(r.Eta);
        if (r.ClearTouchDown) flight.RecordTouchDown(null);
        else if (r.TouchDown is { } touchDown) flight.RecordTouchDown(touchDown);
        if (r.ClearOnBlock) flight.RecordOnBlock(null);
        else if (r.OnBlock is { } onBlock) flight.RecordOnBlock(onBlock);
        if (!r.ClearTouchDown)
            AutoSetRules.FillTouchdown(flight, await AutoSetSettings.LoadAsync(config, ct));

        if (!await FinalizeArrivalAsync(flight, previousAircraftCode, IsTaken, ct))
            return new UpdateFlightResult(UpdateFlightOutcome.DuplicateFlight, null);

        return new UpdateFlightResult(UpdateFlightOutcome.Updated, FlightResponseFactory.FromArrival(flight));
    }

    public async Task<UpdateFlightResult> ReplaceDepartureAsync(long id, UpdateDepartureFlightRequest request, CancellationToken ct)
    {
        var flight = await db.Query<DepartureFlight>().FirstOrDefaultAsync(f => f.Id == id, ct);
        if (flight is null)
            return new UpdateFlightResult(UpdateFlightOutcome.NotFound, null);

        var r = request with { FlightNumber = FlightNumberFormat.Normalize(request.FlightNumber) };
        if (flight.ArrivalFlightId is { } arrivalId
            && await db.Query<ArrivalFlight>().AsNoTracking().FirstOrDefaultAsync(f => f.Id == arrivalId, ct) is { } linkedArrival
            && FlightTimeRules.Rotation(linkedArrival.Sta, FlightTimeRules.ArrivalRecorded(linkedArrival.TouchDown, linkedArrival.OnBlock), r.Std, FlightTimeRules.DepartureRecorded(r.OffBlock ?? flight.OffBlock, r.TakeOff ?? flight.TakeOff)) is { } departureError)
            return new UpdateFlightResult(UpdateFlightOutcome.InvalidTimes, null, departureError);

        var day = await FlightDay.LoadAsync(db, ct);
        var rescheduled = flight.Std != r.Std;
        var flightDate = rescheduled ? day.Of(r.Std) : flight.FlightDate;
        var identityChanged = flightDate != flight.FlightDate || FlightDay.NumberKey(flight.FlightNumber) != FlightDay.NumberKey(r.FlightNumber);
        Task<bool> IsTaken() => FlightDay.IsTakenAsync<DepartureFlight>(db, r.FlightNumber, flightDate, id, ct);
        if (identityChanged && await IsTaken())
            return new UpdateFlightResult(UpdateFlightOutcome.DuplicateFlight, null);

        if (r.AirlineCode is { } airline && !await UpdateFlightSteps.TryApplyAirlineAsync(db, flight, airline, ct))
            return new UpdateFlightResult(UpdateFlightOutcome.UnknownAirline, null);

        UpdateFlightSteps.ApplyFlightNumber(flight, r.FlightNumber);
        FlightStatusChanges.Apply(flight, r.StatusCode, await RightsAsync(ct));
        if (rescheduled)
        {
            flight.UpdateStd(r.Std);
            flight.SetFlightDate(flightDate);
        }
        flight.UpdateDestination(r.DestinationAirportCode, r.NextAirportCode);

        var previousAircraftCode = flight.AircraftCode;
        UpdateFlightSteps.ApplyCommonFields(flight,
            new CommonFlightUpdateFields(r.CallSign, r.CodeshareNumber, r.FlightTypeCode, r.AircraftCode, r.AircraftTypeCode,
                r.OperatingAirlineCode, r.TerminalCode, r.ParkPositionCode, r.HandlingAgentCode, r.Comment,
                r.PaxTotal, r.PaxTransit, r.PaxAssistanceRequired, r.Pax1, r.Pax2, r.Pax3, r.CrewNumber, r.CrewCockpit,
                r.BaggageWeight, r.BaggageTotal, r.CargoWeight, r.MailWeight, r.TotalWeight, r.EquipmentWeight, r.CabinLuggage));
        flight.UpdateEtd(r.Etd);
        if (r.OffBlock is { } offBlock) flight.RecordOffBlock(offBlock);
        if (r.TakeOff is { } takeOff) flight.RecordTakeOff(takeOff);

        if (!await FinalizeDepartureAsync(flight, previousAircraftCode, IsTaken, ct))
            return new UpdateFlightResult(UpdateFlightOutcome.DuplicateFlight, null);

        return new UpdateFlightResult(UpdateFlightOutcome.Updated, FlightResponseFactory.FromDeparture(flight));
    }

    public async Task PatchArrivalAsync(ArrivalFlight flight, ArrivalFlightUpdated message, CancellationToken ct)
    {
        var previousAircraftCode = flight.AircraftCode;
        flight.ApplyUpdate(KeepValidTimes(flight, message with { StatusCode = KeepAllowedStatus(flight, message.StatusCode) }));
        AutoSetRules.FillTouchdown(flight, await AutoSetSettings.LoadAsync(config, ct));
        // A patch changes neither the number nor the scheduled time.
        await FinalizeArrivalAsync(flight, previousAircraftCode, () => Task.FromResult(false), ct);
    }

    public async Task PatchDepartureAsync(DepartureFlight flight, DepartureFlightUpdated message, CancellationToken ct)
    {
        var previousAircraftCode = flight.AircraftCode;
        flight.ApplyUpdate(KeepValidTimes(flight, message with { FlightStatusCode = KeepAllowedStatus(flight, message.FlightStatusCode) }));
        // A patch changes neither the number nor the scheduled time.
        await FinalizeDepartureAsync(flight, previousAircraftCode, () => Task.FromResult(false), ct);
    }

    // Replace and patch both end here, so the country type follows the route however it changed.
    private async Task<bool> FinalizeArrivalAsync(ArrivalFlight flight, string? previousAircraftCode, Func<Task<bool>> isTaken, CancellationToken ct)
    {
        flight.UpdateCountryType(await countryTypeResolver.ResolveAsync([flight.OriginAirportCode, flight.PreviousAirportCode], ct));
        await ruleEngine.EvaluateAsync(RuleTrigger.ArrivalUpdated, flight, ct);
        await ruleEngine.EvaluateAsync(RuleTrigger.FlightUpdated, flight, ct);
        await resourceAutoClose.CloseAllIfCompletedAsync(flight, ct);
        if (!await FlightDay.TrySaveAsync(db, isTaken, ct))
            return false;
        await UpdateFlightSteps.RelinkIfAircraftChangedAsync(previousAircraftCode, flight.AircraftCode, c => autoLinker.TryLinkArrivalAsync(flight, c), ct);
        return true;
    }

    private async Task<bool> FinalizeDepartureAsync(DepartureFlight flight, string? previousAircraftCode, Func<Task<bool>> isTaken, CancellationToken ct)
    {
        flight.UpdateCountryType(await countryTypeResolver.ResolveAsync([flight.DestinationAirportCode, flight.NextAirportCode], ct));
        await ruleEngine.EvaluateAsync(RuleTrigger.DepartureUpdated, flight, ct);
        await ruleEngine.EvaluateAsync(RuleTrigger.FlightUpdated, flight, ct);
        await resourceAutoClose.CloseAllIfCompletedAsync(flight, ct);
        if (!await FlightDay.TrySaveAsync(db, isTaken, ct))
            return false;

        await UpdateFlightSteps.RelinkIfAircraftChangedAsync(previousAircraftCode, flight.AircraftCode,
            c => autoLinker.TryLinkDepartureAsync(flight, c), ct);
        return true;
    }

    // A message whose times break a time rule loses those times; its other fields still apply.
    private ArrivalFlightUpdated KeepValidTimes(ArrivalFlight flight, ArrivalFlightUpdated m)
    {
        var errors = FlightTimeRules.Arrival(m.TouchDown ?? flight.TouchDown, m.OnBlock ?? flight.OnBlock, Now);
        if (errors.Count == 0)
            return m;

        logger?.LogWarning("Arrival {Flight}: times of an update ignored: {Errors}", flight.FlightNumber, string.Join(" ", errors));
        return m with { TouchDown = null, OnBlock = null };
    }

    private DepartureFlightUpdated KeepValidTimes(DepartureFlight flight, DepartureFlightUpdated m)
    {
        var errors = FlightTimeRules.Departure(m.OffBlock ?? flight.OffBlock, m.TakeOff ?? flight.TakeOff, Now);
        if (errors.Count == 0)
            return m;

        logger?.LogWarning("Departure {Flight}: times of an update ignored: {Errors}", flight.FlightNumber, string.Join(" ", errors));
        return m with { TakeOff = null, OffBlock = null };
    }

    // A message never bills or unbills a flight and cannot make a change the status table forbids. The change is dropped
    // with a warning and the rest of the message still applies.
    private string? KeepAllowedStatus(OpsFlight flight, string? status)
    {
        if (status is null || status == flight.Status)
            return status;
        if (status == FlightStatusCodes.Invoiced)
        {
            logger?.LogWarning("Flight {FlightId} {Flight}: status INV in a message ignored; billing status is not set by messages.", flight.Id, flight.FlightNumber);
            return null;
        }

        var decision = FlightStatusPolicy.Check(flight is ArrivalFlight, flight.Status, status, StatusRights.None);
        if (decision.IsAllowed)
            return status;

        logger?.LogWarning("Flight {FlightId} {Flight}: status change {From} to {To} in a message ignored. {Reason}",
            flight.Id, flight.FlightNumber, flight.Status, status, decision.Reason);
        return null;
    }

    private async Task<StatusRights> RightsAsync(CancellationToken ct) =>
        rightsProvider is null ? StatusRights.None : await rightsProvider.GetAsync(ct);

    private DateTimeOffset Now => (clock ?? TimeProvider.System).GetUtcNow();
}
