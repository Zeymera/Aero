using System.Text.RegularExpressions;
using Aero.Fids.Domain;

namespace Aero.Fids.Application.AirlineLogos;

/// <summary>Size names and limits for airline logos.</summary>
public static partial class AirlineLogoRules
{
    public const long MaxFileBytes = 1024 * 1024;
    public const int MaxDimension = 2048;

    // One size name per resource a screen shows an airline logo for.
    public const string List = "list";
    public const string Counter = "counter";
    public const string Gate = "gate";
    public const string ArrivalBelt = "arrival-belt";
    public const string DepartureBelt = "departure-belt";

    /// <summary>The names the admin page offers. Designs written before these names existed ask for sm, md and lg, which are ordinary custom names.</summary>
    public static readonly IReadOnlyList<string> ResourceSizeNames = [List, Counter, Gate, ArrivalBelt, DepartureBelt];

    public static readonly IReadOnlyList<string> LegacySizeNames = ["sm", "md", "lg"];

    [GeneratedRegex("^[A-Z0-9_-]{1,20}$")]
    private static partial Regex CodePattern();

    [GeneratedRegex("^[A-Z0-9_-]{1,20}$")]
    private static partial Regex PurposePattern();

    /// <summary>
    /// The stored purpose: empty for no purpose (the normal logo), otherwise upper case and trimmed like an airline code, so a check-in class code
    /// is a purpose as it is. Null when it is not usable.
    /// </summary>
    public static string? NormalizePurpose(string? purpose)
    {
        var value = purpose?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(value))
            return string.Empty;
        return PurposePattern().IsMatch(value) ? value : null;
    }

    public static string RequirePurpose(string? purpose) =>
        NormalizePurpose(purpose) ?? throw new FidsValidationException("The purpose may only have letters, digits, '-' and '_' (at most 20).");

    /// <summary>The trimmed text, or null when it is empty, longer than <see cref="Aero.Fids.Domain.AirlineLogos.AirlineLogo.MaxTextLength"/> or has control characters.</summary>
    public static string? NormalizeText(string? text)
    {
        var value = text?.Trim();
        return value is { Length: > 0 and <= Aero.Fids.Domain.AirlineLogos.AirlineLogo.MaxTextLength } && !value.Any(char.IsControl) ? value : null;
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{0,19}$")]
    private static partial Regex SizePattern();

    /// <summary>Upper case, trimmed; null when it is not a usable airline code.</summary>
    public static string? NormalizeCode(string? code)
    {
        var value = code?.Trim().ToUpperInvariant();
        return value is not null && CodePattern().IsMatch(value) ? value : null;
    }

    /// <summary>Lower case, trimmed; null when it is not a usable size name.</summary>
    public static string? NormalizeSize(string? size)
    {
        var value = size?.Trim().ToLowerInvariant();
        return value is not null && SizePattern().IsMatch(value) ? value : null;
    }

    public static string RequireCode(string? code) =>
        NormalizeCode(code) ?? throw new FidsValidationException("The airline code may only have letters, digits, '-' and '_' (at most 20).");

    public static string RequireSize(string? size) =>
        NormalizeSize(size) ?? throw new FidsValidationException(
            "The size name may only have letters, digits, '-' and '_' (at most 20) and must start with a letter or digit.");
}
