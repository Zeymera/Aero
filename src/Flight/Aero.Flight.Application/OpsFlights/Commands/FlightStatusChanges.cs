using Aero.Flight.Domain.Metadatas;
using Aero.Flight.Domain.Ops;

namespace Aero.Flight.Application.OpsFlights.Commands;

// What the current caller may do with the billing statuses. The API supplies the request's user; everything else has none.
public interface IStatusRightsProvider
{
    Task<StatusRights> GetAsync(CancellationToken ct);
}

internal sealed class NoStatusRights : IStatusRightsProvider
{
    public Task<StatusRights> GetAsync(CancellationToken ct) => Task.FromResult(StatusRights.None);
}

// Applies a status change through FlightStatusPolicy for the screens and the API. Messages filter through the policy
// in FlightUpdateService instead, because they ignore a refused status rather than fail.
internal static class FlightStatusChanges
{
    // An invoiced flight stays with BilledFlightGuard: the one change it accepts is the billing system's INV to COM.
    public static void Apply(OpsFlight flight, string to, StatusRights rights)
    {
        if (flight.Status == to)
            return;

        if (flight.Status == FlightStatusCodes.Invoiced)
        {
            if (to == FlightStatusCodes.Completed && rights.ReverseInvoice)
                flight.ReverseInvoice();
            else
                UpdateFlightSteps.ApplyStatus(flight, to);
            return;
        }

        var decision = FlightStatusPolicy.Check(flight is ArrivalFlight, flight.Status, to, rights);
        if (!decision.IsAllowed)
            throw new FlightStatusChangeException(decision.Reason!);

        UpdateFlightSteps.ApplyStatus(flight, to);
    }
}
