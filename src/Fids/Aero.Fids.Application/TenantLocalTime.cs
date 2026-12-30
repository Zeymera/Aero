namespace Aero.Fids.Application;

public static class TenantLocalTime
{
    public static string Format(DateTimeOffset utc, string tenantTimeZoneId) =>
            TimeZoneInfo.ConvertTime(utc, Resolve(tenantTimeZoneId)).ToString("HH:mm");

    /// <summary>A plain date and time at the tenant, for admin pages: 2026-12-28 14:05.</summary>
    public static string FormatDateTime(DateTimeOffset utc, string tenantTimeZoneId) =>
        TimeZoneInfo.ConvertTime(utc, Resolve(tenantTimeZoneId)).ToString("yyyy-MM-dd HH:mm");

    public static string? FormatOrNull(DateTimeOffset? utc, string tenantTimeZoneId) =>
        utc is { } value ? Format(value, tenantTimeZoneId) : null;

    /// <summary>The IANA id of a time zone (as browsers expect it); a Windows id is converted, an unknown one falls back to UTC.</summary>
    public static string IanaId(string tenantTimeZoneId)
    {
        var zone = Resolve(tenantTimeZoneId);
        if (zone.HasIanaId)
            return zone.Id;
        return TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana) ? iana : "UTC";
    }

    public static int UtcOffsetMinutes(DateTimeOffset utc, string tenantTimeZoneId) =>
        (int)Resolve(tenantTimeZoneId).GetUtcOffset(utc).TotalMinutes;

    /// <summary>The calendar date at the tenant, for an instant. An unknown time zone falls back to UTC.</summary>
    public static DateOnly DateOf(DateTimeOffset utc, string tenantTimeZoneId) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utc, Resolve(tenantTimeZoneId)).DateTime);

    /// <summary>The wall-clock date and time at the tenant, for an instant. An unknown time zone falls back to UTC.</summary>
    public static DateTime LocalNow(DateTimeOffset utc, string tenantTimeZoneId) =>
        TimeZoneInfo.ConvertTime(utc, Resolve(tenantTimeZoneId)).DateTime;

    /// <summary>The instant a calendar day starts at the tenant. An unknown time zone falls back to UTC.</summary>
    public static DateTimeOffset StartOfDayUtc(DateOnly date, string tenantTimeZoneId)
    {
        var zone = Resolve(tenantTimeZoneId);
        var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        // Midnight does not exist where a clock change skips it: the day then starts when the clock restarts.
        while (zone.IsInvalidTime(local))
            local = local.AddMinutes(30);
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone), TimeSpan.Zero);
    }

    private static TimeZoneInfo Resolve(string tenantTimeZoneId)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(tenantTimeZoneId);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }
}
