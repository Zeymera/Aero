using Aero.Fids.Domain.Settings;

namespace Aero.Fids.Application.Settings;

public interface ISettingsService
{
    /// <summary>The tenant's display time zone: what "today" and the clock on the screens use.</summary>
    Task<string> GetTimeZoneAsync(CancellationToken ct);

    Task SetTimeZoneAsync(string timeZoneId, CancellationToken ct);

    /// <summary>The colour of each remark tone ("ok", "info", "warn", "alert", "muted"), saved ones over the defaults.</summary>
    Task<IReadOnlyDictionary<string, string>> GetRemarkColorsAsync(CancellationToken ct);

    /// <summary>Saves the colours (#rgb or #rrggbb). A colour equal to its default is not stored, so the default can change later.</summary>
    Task SetRemarkColorsAsync(IReadOnlyDictionary<string, string> colors, CancellationToken ct);

    /// <summary>The language of the screens that do not name one (a code such as "en" or "de").</summary>
    Task<string> GetDefaultLanguageAsync(CancellationToken ct);

    Task SetDefaultLanguageAsync(string language, CancellationToken ct);

    /// <summary>Seconds a screen shows each airport of a flight with more than one route airport.</summary>
    Task<int> GetRouteRotationSecondsAsync(CancellationToken ct);

    /// <summary>Saves the interval; it must be between <see cref="RouteRotation.MinSeconds"/> and <see cref="RouteRotation.MaxSeconds"/>.</summary>
    Task SetRouteRotationSecondsAsync(int seconds, CancellationToken ct);

    /// <summary>Minutes after its actual on-block time that an arrival leaves the boards, and after its actual take-off time a departure.</summary>
    Task<BoardRemovalMinutes> GetBoardRemovalAsync(CancellationToken ct);

    /// <summary>
    /// Saves both times; each is whole minutes from <see cref="BoardRemoval.MinMinutes"/> to <see cref="BoardRemoval.MaxMinutes"/>.
    /// The next eviction run uses them.
    /// </summary>
    Task SetBoardRemovalAsync(BoardRemovalMinutes minutes, CancellationToken ct);

    /// <summary>The time of day (airport local time) at which Aero Flight is asked for all flights and metadata once a day. 00:10 when not set.</summary>
    Task<TimeOnly> GetDailyReloadTimeAsync(CancellationToken ct);

    /// <summary>Saves the time (HH:mm). Empty saves the default 00:10; anything else that is not a time is rejected. The next tick of the daily reload uses it.</summary>
    Task SetDailyReloadTimeAsync(string? time, CancellationToken ct);

    /// <summary>Minutes the estimated time must differ from the scheduled time by before screens show it. 15 when not set.</summary>
    Task<int> GetEstimatedTimeLimitAsync(CancellationToken ct);

    /// <summary>Saves the limit, from <see cref="EstimatedTimeLimit.MinMinutes"/> to <see cref="EstimatedTimeLimit.MaxMinutes"/>. The next payload built for a screen uses it.</summary>
    Task SetEstimatedTimeLimitAsync(int minutes, CancellationToken ct);

    Task<LanguageRotation> GetLanguageRotationAsync(CancellationToken ct);

    /// <summary>
    /// Saves the rotation. Turned on, it needs at least two of the airport's languages and between
    /// <see cref="LanguageRotation.MinSeconds"/> and <see cref="LanguageRotation.MaxSeconds"/> seconds for each.
    /// </summary>
    Task SetLanguageRotationAsync(LanguageRotation rotation, CancellationToken ct);
}
