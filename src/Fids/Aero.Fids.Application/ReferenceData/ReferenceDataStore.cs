using Aero.Fids.Application.Datasets;
using Aero.Fids.Domain.Boards;
using Aero.Fids.Domain.ReferenceData;
using Aero.Flight.Contracts.Datasets;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Text.Json;

namespace Aero.Fids.Application.ReferenceData;

/// <summary>What one requested list did: its rows now (the old rows when it failed) and why it failed.</summary>
public sealed record ReferenceListResult(string Name, bool Loaded, int Count, string? Error);

/// <summary>
/// <see cref="Loaded"/> is true when at least one list was replaced. <see cref="Failure"/> is set when the whole request failed. <see cref="Lists"/>
/// has one entry per requested list.
/// </summary>
public sealed record ReferenceLoadResult(bool Loaded, DatasetFailure? Failure, IReadOnlyList<ReferenceListResult>? Lists = null);

/// <summary>
/// Airports, airlines, countries, terminals and resources per tenant, requested from Flight (the metadata dataset) at start-up and by the
/// "Request flight data" and "Request metadata" buttons, and kept current by the Flight metadata change messages. Register it as a singleton.
/// </summary>
public interface IReferenceDataStore
{
    /// <summary>Loads the tenant once. A failed load is retried on a later call, after a cooldown. Returns whether it is loaded.</summary>
    Task<bool> EnsureLoadedAsync(string tenantId, CancellationToken ct);

    /// <summary>Requests the tenant again from Flight and replaces what is held in one step. On a failure the old data stays and the result says why.</summary>
    Task<ReferenceLoadResult> ReloadAsync(string tenantId, CancellationToken ct);

    /// <summary>
    /// Requests only the lists in <paramref name="names"/> (see <see cref="MetadataDatasetNames"/>). A list that fails keeps its old rows and the others
    /// are replaced. A tenant that holds no data yet gets every list, since a partial snapshot would count as loaded.
    /// </summary>
    Task<ReferenceLoadResult> ReloadAsync(string tenantId, IReadOnlyCollection<string> names, CancellationToken ct);

    bool IsLoaded(string tenantId);

    IReadOnlyCollection<string> LoadedTenants { get; }

    /// <summary>The tenant's current snapshot; empty until loaded.</summary>
    TenantReferenceData Get(string tenantId);

    /// <summary>Applies one change message. Ignored for a tenant that is not loaded: its load reads the current data.</summary>
    bool Apply(string tenantId, string entity, string operation, string code, JsonElement? data);
}

public sealed class ReferenceDataStore(
    IDatasetClient datasets, ITenantTimeZones timeZones, IDatasetRequestLog requestLog, TimeProvider clock, ILogger<ReferenceDataStore> logger)
    : IReferenceDataStore
{
    private static readonly TimeSpan _retryCooldown = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<string, TenantReferenceData> _data = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Lazy<Task<ReferenceLoadResult>>> _loads = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _failedAt = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<string> LoadedTenants => [.. _data.Keys];

    public bool IsLoaded(string tenantId) => _data.ContainsKey(tenantId);

    public TenantReferenceData Get(string tenantId) => _data.GetValueOrDefault(tenantId) ?? TenantReferenceData.Empty;

    public async Task<bool> EnsureLoadedAsync(string tenantId, CancellationToken ct)
    {
        if (IsLoaded(tenantId))
            return true;

        if (!_loads.ContainsKey(tenantId) && _failedAt.TryGetValue(tenantId, out var failedAt) && clock.GetUtcNow() - failedAt < _retryCooldown)
            return false;

        // The request outlives a caller that stops waiting: the next caller shares it.
        var lazy = _loads.GetOrAdd(tenantId, static (id, self) => new Lazy<Task<ReferenceLoadResult>>(() => self.LoadAsync(id, null)), this);
        var loaded = (await lazy.Value.WaitAsync(ct)).Loaded;
        _loads.TryRemove(new KeyValuePair<string, Lazy<Task<ReferenceLoadResult>>>(tenantId, lazy));
        if (loaded)
            _failedAt.TryRemove(tenantId, out _);
        else
            _failedAt[tenantId] = clock.GetUtcNow();
        return loaded;
    }

    public Task<ReferenceLoadResult> ReloadAsync(string tenantId, CancellationToken ct) => ReloadCoreAsync(tenantId, null, ct);

    public Task<ReferenceLoadResult> ReloadAsync(string tenantId, IReadOnlyCollection<string> names, CancellationToken ct) =>
        ReloadCoreAsync(tenantId, names, ct);

    private async Task<ReferenceLoadResult> ReloadCoreAsync(string tenantId, IReadOnlyCollection<string>? names, CancellationToken ct)
    {
        var result = await LoadAsync(tenantId, names).WaitAsync(ct);
        if (result.Loaded)
            _failedAt.TryRemove(tenantId, out _);
        return result;
    }

    public bool Apply(string tenantId, string entity, string operation, string code, JsonElement? data)
    {
        while (_data.TryGetValue(tenantId, out var current))
        {
            var next = current.With(entity, operation, code, data);
            if (ReferenceEquals(next, current))
                return false;
            if (_data.TryUpdate(tenantId, next, current))
                return true;
        }

        return false;
    }

    // names null: every list, and a list the reply leaves out counts as empty. Names given for a tenant that holds data: only those lists, and a
    // list the reply leaves out failed and keeps its old rows.
    private async Task<ReferenceLoadResult> LoadAsync(string tenantId, IReadOnlyCollection<string>? names)
    {
        var partial = false;
        IReadOnlyList<string> requested = MetadataDatasetNames.All;
        if (names is { Count: > 0 } && IsLoaded(tenantId))
        {
            var wanted = MetadataDatasetNames.All.Where(n => names.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList();
            if (wanted.Count > 0)
            {
                requested = wanted;
                partial = wanted.Count < MetadataDatasetNames.All.Count;
            }
        }

        var result = await datasets.RequestMetadataAsync(tenantId, requested, CancellationToken.None);
        if (result.Data is not { } reply)
        {
            var failure = result.Failure!;
            logger.LogError(
                "Could not load reference data for tenant {TenantId}: {Code}; screens show codes instead of names until it loads. {Reasons}",
                tenantId, failure.Code, string.Join("; ", failure.Reasons));
            var reason = failure.Reasons.Count > 0 ? $"{failure.Message} {string.Join("; ", failure.Reasons)}" : failure.Message;
            var held = Get(tenantId);
            var failed = new List<ReferenceListResult>();
            foreach (var name in requested)
            {
                requestLog.RecordFailure(tenantId, name, reason);
                failed.Add(new(name, false, CountOf(held, name), reason));
            }

            return new(false, failure, failed);
        }

        timeZones.Set(tenantId, result.TenantTimeZone);
        var current = Get(tenantId);
        var lists = new List<ReferenceListResult>();

        // Takes the reply's list when it was requested and sent; otherwise the held one.
        IReadOnlyList<T> Pick<T>(string name, IReadOnlyList<T>? fromReply, IReadOnlyList<T> held)
        {
            if (!requested.Contains(name))
                return held;

            if (fromReply is null && partial)
            {
                const string reason = "Flight did not send this list.";
                requestLog.RecordFailure(tenantId, name, reason);
                lists.Add(new(name, false, held.Count, reason));
                return held;
            }

            var rows = fromReply ?? [];
            requestLog.RecordSuccess(tenantId, name, rows.Count);
            lists.Add(new(name, true, rows.Count, null));
            return rows;
        }

        var airports = Pick(MetadataDatasetNames.Airports, reply.Airports, current.Airports);
        var airlines = Pick(MetadataDatasetNames.Airlines, reply.Airlines, current.Airlines);
        var countries = Pick(MetadataDatasetNames.Countries, reply.Countries, current.Countries);
        var terminals = Pick(MetadataDatasetNames.Terminals, reply.Terminals, current.Terminals);
        var resources = new Dictionary<string, IReadOnlyList<ResourceInfo>>(StringComparer.OrdinalIgnoreCase)
        {
            [DisplayClientTypes.Gate] = Pick(MetadataDatasetNames.Gates, reply.Gates, current.ResourcesOf(DisplayClientTypes.Gate)),
            [DisplayClientTypes.Counter] = Pick(MetadataDatasetNames.Counters, reply.Counters, current.ResourcesOf(DisplayClientTypes.Counter)),
            [DisplayClientTypes.ArrivalBelt] = Pick(MetadataDatasetNames.ArrivalBelts, reply.ArrivalBelts, current.ResourcesOf(DisplayClientTypes.ArrivalBelt)),
            [DisplayClientTypes.DepartureBelt] = Pick(MetadataDatasetNames.DepartureBelts, reply.DepartureBelts, current.ResourcesOf(DisplayClientTypes.DepartureBelt)),
            [DisplayClientTypes.Spot] = Pick(MetadataDatasetNames.ParkPositions, reply.ParkPositions, current.ResourcesOf(DisplayClientTypes.Spot)),
        };
        var flightTypes = Pick(MetadataDatasetNames.FlightTypes, reply.FlightTypes, current.FlightTypes);
        // Inactive classes are not shown by FIDS: only the active rows count and are kept.
        var checkinClasses = Pick(MetadataDatasetNames.CheckinClasses, TenantReferenceData.ActiveCheckinClasses(reply.CheckinClasses), current.CheckinClasses);

        // One swap: readers see the old snapshot or the new one.
        _data[tenantId] = new TenantReferenceData(airports, airlines, countries, terminals, resources, flightTypes, checkinClasses);
        logger.LogInformation(
            "Loaded reference data for tenant {TenantId}: {Loaded} of {Requested} requested lists, {Airports} airports, {Airlines} airlines, {Countries} countries, {Terminals} terminals, {FlightTypes} flight types, {CheckinClasses} check-in classes, {Resources} resources.",
            tenantId, lists.Count(l => l.Loaded), lists.Count, airports.Count, airlines.Count, countries.Count, terminals.Count, flightTypes.Count, checkinClasses.Count, resources.Values.Sum(r => r.Count));

        return new(lists.Any(l => l.Loaded), null, lists);
    }

    private static int CountOf(TenantReferenceData data, string name) => name switch
    {
        MetadataDatasetNames.Airports => data.Airports.Count,
        MetadataDatasetNames.Airlines => data.Airlines.Count,
        MetadataDatasetNames.Countries => data.Countries.Count,
        MetadataDatasetNames.Terminals => data.Terminals.Count,
        MetadataDatasetNames.Gates => data.ResourcesOf(DisplayClientTypes.Gate).Count,
        MetadataDatasetNames.Counters => data.ResourcesOf(DisplayClientTypes.Counter).Count,
        MetadataDatasetNames.ArrivalBelts => data.ResourcesOf(DisplayClientTypes.ArrivalBelt).Count,
        MetadataDatasetNames.DepartureBelts => data.ResourcesOf(DisplayClientTypes.DepartureBelt).Count,
        MetadataDatasetNames.ParkPositions => data.ResourcesOf(DisplayClientTypes.Spot).Count,
        MetadataDatasetNames.FlightTypes => data.FlightTypes.Count,
        MetadataDatasetNames.CheckinClasses => data.CheckinClasses.Count,
        _ => 0,
    };
}
