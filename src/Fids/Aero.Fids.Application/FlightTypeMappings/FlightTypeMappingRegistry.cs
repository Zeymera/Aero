using Aero.Fids.Application.Persistence;
using Aero.Fids.Application.ReferenceData;
using Aero.Fids.Domain.Flights;
using Aero.Fids.Domain.ReferenceData;
using Aero.Shared.Application.Tenancy;
using Aero.Shared.Domain;
using Microsoft.EntityFrameworkCore;
using System.Collections.Concurrent;

namespace Aero.Fids.Application.FlightTypeMappings;

public sealed class FlightTypeMappingRegistry(IFidsDbContextFactory dbFactory, ITenantStore tenantStore, IReferenceDataStore referenceData)
    : IFlightTypeMappingRegistry
{
    // Only the rows are cached. The flight types of the reference data are read on every call, so a change Flight sends counts at once.
    private readonly ConcurrentDictionary<string, Task<IReadOnlyList<FlightTypeMapping>>> _byTenant = new(StringComparer.OrdinalIgnoreCase);

    public Task<IReadOnlyList<string>> GetRequestedCodesAsync(string tenantId, CancellationToken ct) =>
        ReadAsync(tenantId, FlightTypeSelection.RequestedCodes, ct);

    public async Task<IReadOnlyList<string>> GetAllCodesAsync(string tenantId, CancellationToken ct)
    {
        var all = await ReadAsync(tenantId, FlightTypeSelection.AllCodes, ct);
        return all.Count > 0 ? all : await GetRequestedCodesAsync(tenantId, ct);
    }

    private async Task<IReadOnlyList<string>> ReadAsync(
        string tenantId, Func<IReadOnlyCollection<FlightTypeMapping>, IReadOnlyCollection<FlightTypeInfo>, IReadOnlyList<string>> select, CancellationToken ct)
    {
        var task = _byTenant.GetOrAdd(tenantId, id => LoadAsync(id, ct));
        try
        {
            return select([.. await task], referenceData.Get(tenantId).FlightTypes);
        }
        catch
        {
            _byTenant.TryRemove(new KeyValuePair<string, Task<IReadOnlyList<FlightTypeMapping>>>(tenantId, task));
            throw;
        }
    }

    public void Invalidate(string tenantId) => _byTenant.TryRemove(tenantId, out _);

    private async Task<IReadOnlyList<FlightTypeMapping>> LoadAsync(string tenantId, CancellationToken ct)
    {
        var connectionString = await tenantStore.GetRequiredSettingValueAsync(tenantId, TenantInterfaceSettingConst.FidsConnectionStringKey, ct);
        await using var db = dbFactory.Create(connectionString);
        return await db.FlightTypeMappingSet.AsNoTracking().ToListAsync(ct);
    }
}
