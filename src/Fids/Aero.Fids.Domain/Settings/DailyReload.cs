using System.Globalization;

namespace Aero.Fids.Domain.Settings;

/// <summary>
/// The per-airport time of day (airport local time) at which FIDS asks Aero Flight once a day for all flights and metadata. The window of the
/// boards rolls at local midnight, so the default is just after it.
/// </summary>
public static class DailyReload
{
    public const string DefaultText = "00:10";

    public static TimeOnly Default => new(0, 10);

    /// <summary>The saved time, or the default when nothing is saved or the value is not an HH:mm time (never "off").</summary>
    public static TimeOnly Parse(string? value) => TryParse(value, out var time) ? time : Default;

    public static bool TryParse(string? value, out TimeOnly time) =>
        TimeOnly.TryParseExact(value?.Trim(), ["HH:mm", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    public static string Format(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);
}
