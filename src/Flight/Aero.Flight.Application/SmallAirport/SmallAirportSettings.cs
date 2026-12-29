using Aero.Shared.Application.Managers;

namespace Aero.Flight.Application.SmallAirport;

// Per tenant, read from AeroConfiguration (the Settings admin page). Off unless SmallAirport.Enabled is true.
public sealed record SmallAirportSettings(
    bool Enabled,
    int ArrivalTouchdownBeforeOnBlockMinutes,
    int DepartureAtdAfterOffBlockMinutes,
    int CompleteArrivalAfterOnBlockMinutes,
    int CompleteDepartureAfterAtdMinutes)
{
    public const string EnabledName = "SmallAirport.Enabled";
    public const string ArrivalTouchdownBeforeOnBlockName = "SmallAirport.ArrivalTouchdownBeforeOnBlockMinutes";
    public const string DepartureAtdAfterOffBlockName = "SmallAirport.DepartureAtdAfterOffBlockMinutes";
    public const string CompleteArrivalAfterOnBlockName = "SmallAirport.CompleteArrivalAfterOnBlockMinutes";
    public const string CompleteDepartureAfterAtdName = "SmallAirport.CompleteDepartureAfterAtdMinutes";

    public const int DefaultMinutes = 10;

    public static SmallAirportSettings Off { get; } = new(false, DefaultMinutes, DefaultMinutes, DefaultMinutes, DefaultMinutes);

    public static async Task<SmallAirportSettings> LoadAsync(IAeroConfigManager? config, CancellationToken ct)
    {
        if (config is null)
            return Off;

        var enabled = await config.GetAsync(EnabledName, ct);
        if (!string.Equals(enabled?.Trim(), "true", StringComparison.OrdinalIgnoreCase))
            return Off;

        return new SmallAirportSettings(
            true,
            await MinutesAsync(config, ArrivalTouchdownBeforeOnBlockName, ct),
            await MinutesAsync(config, DepartureAtdAfterOffBlockName, ct),
            await MinutesAsync(config, CompleteArrivalAfterOnBlockName, ct),
            await MinutesAsync(config, CompleteDepartureAfterAtdName, ct));
    }

    // A negative value is a typo; it falls back to the default like a missing one.
    private static async Task<int> MinutesAsync(IAeroConfigManager config, string name, CancellationToken ct)
    {
        var minutes = await config.GetIntAsync(name, DefaultMinutes, ct);
        return minutes < 0 ? DefaultMinutes : minutes;
    }
}
