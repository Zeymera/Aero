namespace Aero.Fids.Application.FlightTypeMappings;

/// <summary>The flight types a tenant requests, read from its mapping rows and the flight types of the reference data. Register it as a singleton.</summary>
public interface IFlightTypeMappingRegistry
{
    /// <summary>The upper case codes of the flight types that are visible on boards and screens. Never empty.</summary>
    Task<IReadOnlyList<string>> GetRequestedCodesAsync(string tenantId, CancellationToken ct);

    /// <summary>The upper case codes to put in the flights dataset request: all flight types, so hidden ones are held too. Never empty.</summary>
    Task<IReadOnlyList<string>> GetAllCodesAsync(string tenantId, CancellationToken ct);

    void Invalidate(string tenantId);
}
