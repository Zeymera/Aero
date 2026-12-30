namespace Aero.Fids.Domain.Settings;

/// <summary>
/// The per-airport limit, in minutes, that an estimated time must differ from the scheduled time by (earlier or later) before the
/// screens show it. 0 means every difference of at least one minute counts. The rule itself is <see cref="Flights.ShownEstimate"/>.
/// </summary>
public static class EstimatedTimeLimit
{
    public const int MinMinutes = 0;
    public const int MaxMinutes = 1440;
    public const int DefaultMinutes = 15;

    public static bool IsValid(int minutes) => minutes is >= MinMinutes and <= MaxMinutes;

    /// <summary>The saved minutes, or the default when nothing is saved or the saved value is not a whole number in range.</summary>
    public static int Parse(string? value) =>
        int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var minutes) && IsValid(minutes)
            ? minutes
            : DefaultMinutes;
}
