using Aero.Fids.Contracts.Responses;
using Aero.Fids.Domain.Flights;
using Aero.Fids.Domain.ReferenceData;

namespace Aero.Fids.Application.FlightTypeMappings;

/// <summary>
/// Which flight types FIDS requests. A saved row decides for its code. A flight type Flight lists that has no row is requested
/// when its category is P (passenger). When Flight's list is known, a saved code Flight does not know is left out, because Flight
/// rejects a request with an unknown flight type code.
/// </summary>
public static class FlightTypeSelection
{
    public static IReadOnlyList<string> RequestedCodes(IReadOnlyCollection<FlightTypeMapping> rows, IReadOnlyCollection<FlightTypeInfo> known)
    {
        var knownCodes = known.Select(k => k.Code.ToUpperInvariant()).ToHashSet();
        var codes = List(rows, known)
            .Where(t => t.Requested && (knownCodes.Count == 0 || knownCodes.Contains(t.Code)))
            .Select(t => t.Code)
            .ToList();

        // Never an empty list: Flight reads it as "its default", which would hide that nothing is requested.
        return codes.Count > 0 ? codes : [FlightTypeDefaults.Fallback];
    }

    /// <summary>
    /// The codes to ask Flight for: every flight type Flight lists, so FIDS holds all flights and decides visibility itself. Without a list
    /// from Flight, the saved codes and the requested ones. Flight rejects unknown codes, so a saved code outside a known list is left out.
    /// </summary>
    public static IReadOnlyList<string> AllCodes(IReadOnlyCollection<FlightTypeMapping> rows, IReadOnlyCollection<FlightTypeInfo> known)
    {
        var codes = known.Count > 0
            ? known.Select(k => k.Code.ToUpperInvariant())
            : rows.Select(r => r.Code.ToUpperInvariant()).Concat(RequestedCodes(rows, known));
        return [.. codes.Distinct().Order(StringComparer.Ordinal)];
    }

    /// <summary>A flight without a flight type code is visible.</summary>
    public static bool IsVisible(string? flightTypeCode, IReadOnlyCollection<string> visibleCodes) =>
        flightTypeCode is null || visibleCodes.Contains(flightTypeCode, StringComparer.OrdinalIgnoreCase);

    /// <summary>Every flight type FIDS knows: the saved rows and the types Flight lists, ordered by code.</summary>
    public static IReadOnlyList<FlightTypeMappingResponse> List(IReadOnlyCollection<FlightTypeMapping> rows, IReadOnlyCollection<FlightTypeInfo> known)
    {
        var byCode = new Dictionary<string, FlightTypeMappingResponse>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in known)
        {
            var code = type.Code.ToUpperInvariant();
            byCode[code] = new(code, type.Description, type.Category, IsPassenger(type.Category), false);
        }

        foreach (var row in rows)
        {
            var code = row.Code.ToUpperInvariant();
            byCode.TryGetValue(code, out var listed);
            // What Flight lists wins over what the row kept from the seed or from an earlier list.
            byCode[code] = new(code, listed?.Name ?? row.Name, listed?.Category ?? row.Category, row.Requested, true);
        }

        return [.. byCode.Values.OrderBy(t => t.Code, StringComparer.Ordinal)];
    }

    public static bool IsPassenger(string? category) => string.Equals(category?.Trim(), FlightTypeCategories.Passenger, StringComparison.OrdinalIgnoreCase);
}
