using Aero.Fids.Contracts.Responses;
using Aero.Fids.Domain.Flights;
using Aero.Fids.Domain.ReferenceData;

namespace Aero.Fids.Application.FlightTypeMappings;

/// <summary>
/// Which flight types are visible on boards and screens. A saved row decides for its code. A flight type Flight lists that has no row is
/// visible when its category is P (passenger). When Flight's list is known, a saved code Flight does not know is left out.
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

        // Never an empty list: when nothing is switched on, the default type stays visible.
        return codes.Count > 0 ? codes : [FlightTypeDefaults.Fallback];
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
