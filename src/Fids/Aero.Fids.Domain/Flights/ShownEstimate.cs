namespace Aero.Fids.Domain.Flights;

/// <summary>
/// The one rule that decides whether the Estimated column (STA/ETA, STD/ETD) of a screen shows a flight's estimate, and what the
/// Delayed and Expected remarks say. An estimate is shown when it exists and its distance to the scheduled time, earlier or later,
/// is MORE than the limit in minutes; exactly the limit is not shown. Both times are compared as instants (never as local text)
/// and cut to whole minutes first, because screens show HH:mm: 10:00:59 and 10:15:00 are 15 minutes apart. The same rule feeds the
/// <c>shownEstimatedTimeLocal</c> field and the remarks, so a screen never shows two different times for one fact.
/// </summary>
public static class ShownEstimate
{
    public static bool IsShown(DateTimeOffset scheduled, DateTimeOffset? estimated, int limitMinutes) =>
        estimated is not null && Math.Abs(DifferenceMinutes(scheduled, estimated.Value)) > Math.Max(limitMinutes, 0);

    /// <summary>True when the estimate is shown and later than the schedule.</summary>
    public static bool IsShownLater(DateTimeOffset scheduled, DateTimeOffset? estimated, int limitMinutes) =>
        IsShown(scheduled, estimated, limitMinutes) && DifferenceMinutes(scheduled, estimated!.Value) > 0;

    /// <summary>The local HH:mm text of the estimate when it is shown, else null.</summary>
    public static string? LocalText(FidsFlight f, int limitMinutes) =>
        !string.IsNullOrEmpty(f.EstimatedTimeLocal) && IsShown(f.ScheduledTime, f.EstimatedTime, limitMinutes) ? f.EstimatedTimeLocal : null;

    public static bool IsShown(FidsFlight f, int limitMinutes) => LocalText(f, limitMinutes) is not null;

    public static bool IsShownLater(FidsFlight f, int limitMinutes) =>
        IsShown(f, limitMinutes) && IsShownLater(f.ScheduledTime, f.EstimatedTime, limitMinutes);

    private static long DifferenceMinutes(DateTimeOffset scheduled, DateTimeOffset estimated) => WholeMinutes(estimated) - WholeMinutes(scheduled);

    private static long WholeMinutes(DateTimeOffset t) => Math.DivRem(t.UtcTicks, TimeSpan.TicksPerMinute, out _);
}
