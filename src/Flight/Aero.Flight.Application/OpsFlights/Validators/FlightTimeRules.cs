namespace Aero.Flight.Application.OpsFlights.Validators;

public static class FlightTimeRules
{
    public static readonly TimeSpan FutureTolerance = TimeSpan.FromMinutes(5);

    public const string AtaRequired = "Actual arrival time is required when touchdown or on block is set.";
    public const string AtdRequired = "Actual departure time is required when take-off is set.";

    public static IReadOnlyList<string> Arrival(DateTimeOffset? touchDown, DateTimeOffset? ata, DateTimeOffset? onBlock, DateTimeOffset now)
    {
        var errors = new List<string>();
        if (ata is null && (touchDown is not null || onBlock is not null))
            errors.Add(AtaRequired);
        if (touchDown is { } td && onBlock is { } ob && ob < td)
            errors.Add("On block cannot be before touchdown.");
        if (ata is { } a && onBlock is { } ob2 && ob2 < a)
            errors.Add("On block cannot be before the actual arrival time.");
        AddFuture(errors, now, ("Touchdown", touchDown), ("Actual arrival time", ata), ("On block", onBlock));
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

    public static string? Rotation(DateTimeOffset arrivalSta, DateTimeOffset? arrivalAta, DateTimeOffset departureStd, DateTimeOffset? departureAtd)
    {
        if (departureStd <= arrivalSta)
            return "The departure must be scheduled after the linked arrival.";
        if (arrivalAta is { } ata && departureAtd is { } atd && atd <= ata)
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
