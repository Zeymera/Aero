using Aero.Fids.Application.Flights;
using Aero.Fids.Application.ReferenceData;

namespace Aero.Fids.Web.Boards;

/// <summary>The flights reload of <see cref="BoardReloader"/>, as the daily reload service uses it.</summary>
internal interface IBoardReloader
{
    Task<BoardReloadResult> ReloadAsync(string tenantId, bool reloadMetadata, CancellationToken ct);

    /// <summary>True while a start-up load or a reload of the tenant is running.</summary>
    bool IsBusy(string tenantId);
}

/// <summary>Requests a tenant's boards, or some of its reference data lists, from Flight and sends the result to its connected screens.</summary>
internal sealed class BoardReloader(IFlightBoardBootstrapper bootstrapper, BoardPublisher publisher, IReferenceDataStore referenceData) : IBoardReloader
{
    public bool IsBusy(string tenantId) => bootstrapper.IsBusy(tenantId);

    public async Task<BoardReloadResult> ReloadAsync(string tenantId, bool reloadMetadata, CancellationToken ct)
    {
        var result = await bootstrapper.ReloadAsync(tenantId, reloadMetadata, ct);
        if (result.Error is null)
            await publisher.PublishAllAsync(tenantId, ct, result.Previous);
        else if (result.ReferenceRefreshed)
            await publisher.RefreshNamesAsync(tenantId, ct);
        return result;
    }

    /// <summary>
    /// Requests the named lists. Screens show names from airports, airlines and countries, so when a list was replaced they get fresh boards if
    /// a name changed. The other lists (terminals, gates, ...) are read from the store when a page or screen needs them.
    /// </summary>
    public async Task<ReferenceLoadResult> ReloadMetadataAsync(string tenantId, IReadOnlyCollection<string> names, CancellationToken ct)
    {
        var result = await referenceData.ReloadAsync(tenantId, names, ct);
        if (result.Loaded)
            await publisher.RefreshNamesAsync(tenantId, ct);
        return result;
    }
}
