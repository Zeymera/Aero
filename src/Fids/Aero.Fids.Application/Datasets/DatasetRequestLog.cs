using Aero.Flight.Contracts.Datasets;
using System.Collections.Concurrent;

namespace Aero.Fids.Application.Datasets;

/// <summary>The dataset types FIDS tracks a request time for: the eleven metadata lists (<see cref="MetadataDatasetNames"/>) and the two flight directions.</summary>
public static class TrackedDatasets
{
    public const string Arrivals = "arrivals";
    public const string Departures = "departures";

    public static readonly IReadOnlyList<string> All = [.. MetadataDatasetNames.All, Arrivals, Departures];
}

/// <summary>
/// The last request of one dataset type: when, whether it gave data, how many rows, and why not. <see cref="LoadedAt"/> is the time of the last
/// request that did succeed, kept while later requests fail (the data held is from then).
/// </summary>
public sealed record DatasetRequestRecord(DateTimeOffset At, bool Succeeded, int Count, string? Error, DateTimeOffset? LoadedAt);

/// <summary>
/// When each dataset type was last requested from Flight, per tenant. Kept in memory only: after a restart it is filled again by the start-up
/// load. Live change messages do not count as requests. Register it as a singleton.
/// </summary>
public interface IDatasetRequestLog
{
    void RecordSuccess(string tenantId, string dataset, int count);

    void RecordFailure(string tenantId, string dataset, string error);

    DatasetRequestRecord? Get(string tenantId, string dataset);
}

public sealed class DatasetRequestLog(TimeProvider clock) : IDatasetRequestLog
{
    private readonly ConcurrentDictionary<(string TenantId, string Dataset), DatasetRequestRecord> _records =
        new(new KeyComparer());

    public void RecordSuccess(string tenantId, string dataset, int count)
    {
        var now = clock.GetUtcNow();
        _records[(tenantId, dataset)] = new DatasetRequestRecord(now, true, count, null, now);
    }

    public void RecordFailure(string tenantId, string dataset, string error)
    {
        var key = (tenantId, dataset);
        var now = clock.GetUtcNow();
        _records.AddOrUpdate(
            key,
            _ => new DatasetRequestRecord(now, false, 0, error, null),
            (_, previous) => new DatasetRequestRecord(now, false, previous.Count, error, previous.LoadedAt));
    }

    public DatasetRequestRecord? Get(string tenantId, string dataset) => _records.GetValueOrDefault((tenantId, dataset));

    private sealed class KeyComparer : IEqualityComparer<(string TenantId, string Dataset)>
    {
        public bool Equals((string TenantId, string Dataset) x, (string TenantId, string Dataset) y) =>
            string.Equals(x.TenantId, y.TenantId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(x.Dataset, y.Dataset, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string TenantId, string Dataset) key) =>
            HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(key.TenantId), StringComparer.OrdinalIgnoreCase.GetHashCode(key.Dataset));
    }
}
