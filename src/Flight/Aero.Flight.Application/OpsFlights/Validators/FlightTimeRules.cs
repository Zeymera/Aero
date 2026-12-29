namespace Aero.Flight.Application.OpsFlights.Validators;

public static class FlightTimeRules
{
    public static readonly TimeSpan FutureTolerance = TimeSpan.FromMinutes(5);

    public const string AtdRequired = "Actual departure time is required when take-off is set.";

    public static IReadOnlyList<string> Arrival(DateTimeOffset? touchDown, DateTimeOffset? onBlock, DateTimeOffset now)
    {
        var errors = new List<string>();
        if (touchDown is { } td && onBlock is { } ob && ob < td)
            errors.Add("On block cannot be before touchdown.");
        AddFuture(errors, now, ("Touchdown", touchDown), ("On block", onBlock));
        return errors;
    }

    public static IReadOnlyList<string> Departure(DateTimeOffset? offBlock, DateTimeOffset? atd, DateTimeOffset? takeOff, DateTimeOffset now)
    {
        var errors = new List<string>();
        if (atd is null && takeOff is not null)
            errors.Add(AtdRequired);
        if (offBlock is { } ob && atd is { } d && d < ob)
            errors.Add("The actual departure time cannot be before off block.");
        if (atd is { } d2 && takeOff is { } to && to < d2)
            errors.Add("Take-off cannot be before the actual departure time.");
        if (offBlock is { } ob2 && takeOff is { } to2 && to2 < ob2)
            errors.Add("Take-off cannot be before off block.");
        AddFuture(errors, now, ("Off block", offBlock), ("Actual departure time", atd), ("Take-off", takeOff));
        return errors;
    }

    // The arrival actual time is calculated, never stored: on block, else touchdown, else ETA, else STA.
    public static DateTimeOffset ArrivalActual(DateTimeOffset sta, DateTimeOffset? eta, DateTimeOffset? touchDown, DateTimeOffset? onBlock)
        => ArrivalRecorded(touchDown, onBlock) ?? eta ?? sta;

    public static DateTimeOffset? ArrivalRecorded(DateTimeOffset? touchDown, DateTimeOffset? onBlock) => onBlock ?? touchDown;

    // arrivalRecorded is the arrival actual from touchdown or on block only; an arrival with neither never blocks the departure.
    public static string? Rotation(DateTimeOffset arrivalSta, DateTimeOffset? arrivalRecorded, DateTimeOffset departureStd, DateTimeOffset? departureAtd, DateTimeOffset? departureTakeOff)
    {
        if (departureStd <= arrivalSta)
            return "The departure must be scheduled after the linked arrival.";
        if (arrivalRecorded is { } actual && (departureAtd <= actual || departureTakeOff < actual))
            return "The departure cannot leave before the linked arrival has arrived.";
        return null;
    }

    private static void AddFuture(List<string> errors, DateTimeOffset now, params (string Name, DateTimeOffset? Value)[] times)
    {
        foreach (var (name, value) in times)
            if (value is { } v && v > now + FutureTolerance)
                errors.Add($"{name} cannot be in the future.");
    }
}
