namespace Aero.Flight.Domain.Metadatas;

// What the caller may do with the billing statuses. Inbound messages and jobs have neither.
public readonly record struct StatusRights(bool Invoice, bool ReverseInvoice)
{
    public static StatusRights None => default;
}

public readonly record struct StatusDecision(bool IsAllowed, string? Reason)
{
    public static StatusDecision Allowed => new(true, null);
}

// The one rule table for flight status changes. Pure: the API, the web screens and the inbound processors all ask it.
// It judges a change only; a flight already in a status that breaks the table is left alone until someone changes it.
public static class FlightStatusPolicy
{
    private static readonly string[] _arrivalPath =
        [FlightStatusCodes.Scheduled, FlightStatusCodes.Estimated, FlightStatusCodes.Airborne,
         FlightStatusCodes.Landed, FlightStatusCodes.OnBlock, FlightStatusCodes.Completed];

    private static readonly string[] _departurePath =
        [FlightStatusCodes.Scheduled, FlightStatusCodes.Estimated, FlightStatusCodes.OffBlock,
         FlightStatusCodes.Airborne, FlightStatusCodes.Completed];

    private static readonly string[] _all =
        [FlightStatusCodes.Scheduled, FlightStatusCodes.Estimated, FlightStatusCodes.OffBlock, FlightStatusCodes.Airborne,
         FlightStatusCodes.Landed, FlightStatusCodes.OnBlock, FlightStatusCodes.Completed, FlightStatusCodes.Cancelled,
         FlightStatusCodes.Diverted, FlightStatusCodes.Invoiced];

    public static StatusDecision Check(bool isArrival, string? from, string? to, StatusRights rights)
    {
        from = Normalize(from);
        to = Normalize(to);
        if (to.Length == 0)
            return Refuse(isArrival, from, to, rights, "no status was given");
        if (from == to)
            return StatusDecision.Allowed;
        if (!_all.Contains(to))
            return Refuse(isArrival, from, to, rights, $"{to} is not a flight status");

        var reason = Reason(isArrival, from, to, rights);
        return reason is null ? StatusDecision.Allowed : Refuse(isArrival, from, to, rights, reason);
    }

    // Every status the flight may move to, the current one not included. Meant for pickers and error messages.
    public static IReadOnlyList<string> AllowedNext(bool isArrival, string? from, StatusRights rights)
    {
        from = Normalize(from);
        return [.. _all.Where(to => to != from && Reason(isArrival, from, to, rights) is null)];
    }

    // The statuses a picker lists: the next ones, and the current one so it stays selected.
    public static IReadOnlyList<string> Offered(bool isArrival, string? from, StatusRights rights)
    {
        from = Normalize(from);
        var next = AllowedNext(isArrival, from, rights);
        return from.Length > 0 && _all.Contains(from) ? [.. _all.Where(s => s == from || next.Contains(s))] : next;
    }

    private static string? Reason(bool isArrival, string from, string to, StatusRights rights)
    {
        var path = isArrival ? _arrivalPath : _departurePath;

        return to switch
        {
            FlightStatusCodes.Invoiced => from is FlightStatusCodes.Completed or FlightStatusCodes.Cancelled or FlightStatusCodes.Diverted
                ? rights.Invoice ? null : "invoicing needs the billing permission"
                : "only a completed, cancelled or diverted flight can be invoiced",
            _ when from == FlightStatusCodes.Invoiced => to == FlightStatusCodes.Completed && rights.ReverseInvoice
                ? null
                : "an invoiced flight is final",
            FlightStatusCodes.Cancelled => from is FlightStatusCodes.Scheduled or FlightStatusCodes.Estimated
                ? null
                : "only a flight that has not started can be cancelled",
            FlightStatusCodes.Diverted => !isArrival
                ? "only an arrival can be diverted"
                : from is FlightStatusCodes.Scheduled or FlightStatusCodes.Estimated or FlightStatusCodes.Airborne
                    ? null
                    : "only an arrival that has not landed can be diverted",
            _ when from == FlightStatusCodes.Cancelled => to == FlightStatusCodes.Scheduled ? null : "a cancelled flight can only go back to scheduled",
            _ when from == FlightStatusCodes.Diverted => to is FlightStatusCodes.Airborne or FlightStatusCodes.Completed
                ? null
                : "a diverted flight can only go back to airborne or be completed",
            FlightStatusCodes.Completed => isArrival
                ? from is FlightStatusCodes.Landed or FlightStatusCodes.OnBlock ? null : "an arrival is completed from landed, on block or diverted"
                : from == FlightStatusCodes.Airborne ? null : "a departure is completed from airborne",
            _ when from == FlightStatusCodes.Completed => "a completed flight can only be invoiced",
            _ when !path.Contains(to) => isArrival ? $"{to} does not apply to an arrival" : $"{to} does not apply to a departure",
            _ => OnPath(path, from, to),
        };
    }

    // Forward may skip steps; one step back is a correction. A status off the path moves freely to any step.
    private static string? OnPath(string[] path, string from, string to)
    {
        var fromIndex = Array.IndexOf(path, from);
        if (fromIndex < 0)
            return null;

        var toIndex = Array.IndexOf(path, to);
        return toIndex > fromIndex || toIndex == fromIndex - 1 ? null : "a status can go back one step at most";
    }

    private static StatusDecision Refuse(bool isArrival, string from, string to, StatusRights rights, string why)
    {
        var next = AllowedNext(isArrival, from, rights);
        var allowed = next.Count == 0 ? "none" : string.Join(", ", next);
        var direction = isArrival ? "an arrival" : "a departure";
        return new StatusDecision(false, $"Status {Show(from)} cannot change to {Show(to)} for {direction}: {why}. Allowed next statuses: {allowed}.");
    }

    private static string Show(string status) => status.Length == 0 ? "(none)" : status;

    private static string Normalize(string? status) => status?.Trim().ToUpperInvariant() ?? string.Empty;
}
