using Aero.Fids.Contracts.Responses;

namespace Aero.Fids.Application.FlightTypeMappings;

public interface IFlightTypeMappingService
{
    /// <summary>The saved flight types and the ones Flight lists, each with whether it is requested.</summary>
    Task<IReadOnlyList<FlightTypeMappingResponse>> ListAsync(CancellationToken ct);

    Task<FlightTypeMappingResponse> SetAsync(string code, string? name, string? category, bool requested, CancellationToken ct);

    /// <summary>Removes the saved choice: the flight type is then requested when its category is P.</summary>
    Task<bool> DeleteAsync(string code, CancellationToken ct);
}
