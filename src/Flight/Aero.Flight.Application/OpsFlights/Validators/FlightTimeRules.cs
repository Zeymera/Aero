namespace Aero.Flight.Application.OpsFlights.Validators;

public static class FlightTimeRules
{
    public static readonly TimeSpan FutureTolerance = TimeSpan.FromMinutes(5);

    public static IReadOnlyList<string> Arrival(DateTimeOffset? touchDown, DateTimeOffset? onBlock, DateTimeOffset now)
    {
        var errors = new List<string>();
        if (touchDown is { } td && onBlock is { } ob && ob < td)
            errors.Add("On block cannot be before touchdown.");
        AddFuture(errors, now, ("Touchdown", touchDown), ("On block", onBlock));
        return errors;
    }

    public static IReadOnlyList<string> Departure(DateTimeOffset? offBlock, DateTimeOffset? takeOff, DateTimeOffset now)
    {
        var errors = new List<string>();
        if (offBlock is { } ob && takeOff is { } to && to < ob)
            errors.Add("Take-off cannot be before off block.");
        AddFuture(errors, now, ("Off block", offBlock), ("Take-off", takeOff));
        return errors;
    }

    // The arrival actual time is calculated, never stored: on block, else touchdown, else ETA, else STA.
    public static DateTimeOffset ArrivalActual(DateTimeOffset sta, DateTimeOffset? eta, DateTimeOffset? touchDown, DateTimeOffset? onBlock)
        => ArrivalRecorded(touchDown, onBlock) ?? eta ?? sta;

    public static DateTimeOffset? ArrivalRecorded(DateTimeOffset? touchDown, DateTimeOffset? onBlock) => onBlock ?? touchDown;

    // The departure actual time is calculated, never stored: take-off, else off block, else ETD, else STD.
    public static DateTimeOffset DepartureActual(DateTimeOffset std, DateTimeOffset? etd, DateTimeOffset? offBlock, DateTimeOffset? takeOff)
        => DepartureRecorded(offBlock, takeOff) ?? etd ?? std;

    public static DateTimeOffset? DepartureRecorded(DateTimeOffset? offBlock, DateTimeOffset? takeOff) => takeOff ?? offBlock;

    // arrivalRecorded is the arrival actual from touchdown or on block only; an arrival with neither never blocks the departure.
    // departureRecorded is take-off or off block only; a departure with only ETD or STD never blocks.
    public static string? Rotation(DateTimeOffset arrivalSta, DateTimeOffset? arrivalRecorded, DateTimeOffset departureStd, DateTimeOffset? departureRecorded)
    {
        if (departureStd <= arrivalSta)
            return "The departure must be scheduled after the linked arrival.";
        if (arrivalRecorded is { } actual && departureRecorded < actual)
            return "The departure cannot leave before the linked arrival has arrived.";
        return null;
    }

    private static void AddFuture(List<string> errors, DateTimeOffset now, params (string Name, DateTimeOffset? Value)[] times)
    {
        foreach (var (name, value) in times)
            if (value is { } v && v > now + FutureTolerance)
                errors.Add($"{name} cannot be in the future ({v.UtcDateTime:yyyy-MM-dd HH:mm} UTC, now is {now.UtcDateTime:yyyy-MM-dd HH:mm} UTC).");
    }
}
