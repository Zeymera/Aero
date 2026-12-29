using Aero.Shared.Application.Managers;

namespace Aero.Flight.Application.SmallAirport;

// Per tenant, read from AeroConfiguration (the Settings admin page). Two independent switches, both off unless set to true:
// AutoTouchdown is the arrival half, AutoTakeOff the departure half. The minute settings are shared by whichever half is on.
public sealed record SmallAirportSettings(
    bool AutoTouchdown,
    bool AutoTakeOff,
    int ArrivalTouchdownBeforeOnBlockMinutes,
    int DepartureTakeOffAfterOffBlockMinutes,
    int CompleteArrivalAfterOnBlockMinutes,
    int CompleteDepartureAfterTakeOffMinutes)
{
    public const string AutoTouchdownName = "SmallAirport.AutoTouchdown.Enabled";
    public const string AutoTakeOffName = "SmallAirport.AutoTakeOff.Enabled";
    public const string ArrivalTouchdownBeforeOnBlockName = "SmallAirport.ArrivalTouchdownBeforeOnBlockMinutes";
    public const string DepartureTakeOffAfterOffBlockName = "SmallAirport.DepartureTakeOffAfterOffBlockMinutes";
    public const string CompleteArrivalAfterOnBlockName = "SmallAirport.CompleteArrivalAfterOnBlockMinutes";
    public const string CompleteDepartureAfterTakeOffName = "SmallAirport.CompleteDepartureAfterTakeOffMinutes";

    // The single switch both halves replaced. Only the seeder reads it, to carry its value over, and then deletes it.
    public const string LegacyEnabledName = "SmallAirport.Enabled";

    public const int DefaultMinutes = 10;

    public static SmallAirportSettings Off { get; } = new(false, false, DefaultMinutes, DefaultMinutes, DefaultMinutes, DefaultMinutes);

    // The job has work to do when either half is on.
    public bool Enabled => AutoTouchdown || AutoTakeOff;

    // An existing tenant that had the old switch on gets both new switches on; anything else starts off.
    public static string CarriedOverValue(string? legacyEnabled) => IsTrue(legacyEnabled) ? "true" : "false";

    public static async Task<SmallAirportSettings> LoadAsync(IAeroConfigManager? config, CancellationToken ct)
    {
        if (config is null)
            return Off;

        var autoTouchdown = IsTrue(await config.GetAsync(AutoTouchdownName, ct));
        var autoTakeOff = IsTrue(await config.GetAsync(AutoTakeOffName, ct));
        if (!autoTouchdown && !autoTakeOff)
            return Off;

        return new SmallAirportSettings(
            autoTouchdown,
            autoTakeOff,
            await MinutesAsync(config, ArrivalTouchdownBeforeOnBlockName, ct),
            await MinutesAsync(config, DepartureTakeOffAfterOffBlockName, ct),
            await MinutesAsync(config, CompleteArrivalAfterOnBlockName, ct),
            await MinutesAsync(config, CompleteDepartureAfterTakeOffName, ct));
    }

    private static bool IsTrue(string? value) => string.Equals(value?.Trim(), "true", StringComparison.OrdinalIgnoreCase);

    // A negative value is a typo; it falls back to the default like a missing one.
    private static async Task<int> MinutesAsync(IAeroConfigManager config, string name, CancellationToken ct)
    {
        var minutes = await config.GetIntAsync(name, DefaultMinutes, ct);
        return minutes < 0 ? DefaultMinutes : minutes;
    }
}
