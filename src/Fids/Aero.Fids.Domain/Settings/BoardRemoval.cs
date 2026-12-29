namespace Aero.Fids.Domain.Settings;

/// <summary>How many minutes an arrival stays on the boards after its on-block time and a departure after its take-off time.</summary>
public readonly record struct BoardRemovalMinutes(int Arrival, int Departure)
{
    public static BoardRemovalMinutes Default => new(BoardRemoval.DefaultArrivalMinutes, BoardRemoval.DefaultDepartureMinutes);
}

/// <summary>
/// The per-airport times after which a landed arrival (counted from its actual on-block time) and a departed departure (counted
/// from its actual take-off time) leave the boards. 0 removes the flight as soon as that time has passed.
/// </summary>
public static class BoardRemoval
{
    public const int MinMinutes = 0;
    public const int MaxMinutes = 1440;
    public const int DefaultArrivalMinutes = 45;
    public const int DefaultDepartureMinutes = 30;

    public static bool IsValid(int minutes) => minutes is >= MinMinutes and <= MaxMinutes;

    /// <summary>The saved minutes, or <paramref name="fallback"/> when nothing is saved or the saved value is out of range.</summary>
    public static int Parse(string? value, int fallback) =>
        int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var minutes) && IsValid(minutes)
            ? minutes
            : fallback;
}
