using Aero.Flight.Contracts.Inbound;
using Aero.Flight.Application.OpsFlights.Commands;
using Aero.Flight.Domain.Metadatas;
using Aero.Flight.Domain.Ops;

namespace Aero.Flight.Application.OpsFlights.InboundProcessors;

internal static class FlightMessageMapper
{
    public static void ApplyUpdate(this ArrivalFlight f, ArrivalFlightUpdated m)
    {
        Apply(m.StatusCode, v => ApplyStatus(f, v));
        Apply(m.Eta, v => f.UpdateEta(v));
        Apply(m.TouchDown, v => f.RecordTouchDown(v));
        Apply(m.OnBlock, v => f.RecordOnBlock(v));
        Apply(m.TerminalCode, v => f.UpdateTerminal(v));
        Apply(m.ParkPositionCode, v => f.UpdateParkPosition(v));
        Apply(m.PaxTotal, v => f.UpdatePaxTotal(v));
    }

    public static void ApplyUpdate(this DepartureFlight f, DepartureFlightUpdated m)
    {
        Apply(m.FlightStatusCode, v => ApplyStatus(f, v));
        Apply(m.Etd, v => f.UpdateEtd(v));
        Apply(m.TakeOff, v => f.RecordTakeOff(v));
        Apply(m.OffBlock, v => f.RecordOffBlock(v));
        Apply(m.TerminalCode, v => f.UpdateTerminal(v));
        Apply(m.ParkPositionCode, v => f.UpdateParkPosition(v));
        Apply(m.PaxTotal, v => f.UpdatePaxTotal(v));
    }

    // CNL goes through the same path as the API so CancellationDateTime is set. A message has no billing rights, so it never
    // sets or leaves INV. A change the policy refuses is skipped; FlightUpdateService has already logged it.
    private static void ApplyStatus(OpsFlight f, string status)
    {
        if (FlightStatusPolicy.Check(f is ArrivalFlight, f.Status, status, StatusRights.None).IsAllowed)
            UpdateFlightSteps.ApplyStatus(f, status);
    }

    private static void Apply<T>(T? value, Action<T> apply) where T : struct
    {
        if (value is { } v) apply(v);
    }

    private static void Apply(string? value, Action<string> apply)
    {
        if (value is not null) apply(value);
    }
}
