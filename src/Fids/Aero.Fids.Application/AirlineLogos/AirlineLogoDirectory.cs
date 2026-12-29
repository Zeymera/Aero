using System.Collections.Concurrent;
using Aero.Fids.Application.Persistence;
using Aero.Fids.Domain.AirlineLogos;
using Aero.Shared.Application.Tenancy;
using Aero.Shared.Domain;
using Microsoft.EntityFrameworkCore;

namespace Aero.Fids.Application.AirlineLogos;

/// <summary>
/// The logo of a resource as the data sets tell the screen. <see cref="Purpose"/> is the check-in class code (or other purpose) of the entry that matched,
/// null when only the normal entry (or none) did. <see cref="Text"/> is the default text of a text entry and <see cref="Texts"/> its text by language code;
/// both null for an image entry or none.
/// </summary>
public sealed record ResourceLogo(string? Purpose, string? Text, IReadOnlyDictionary<string, string>? Texts);

/// <summary>What entries a tenant has, without image bytes, kept in memory for the data sets. Built by <see cref="IAirlineLogoDirectory"/>.</summary>
public sealed class AirlineLogoSnapshot(IEnumerable<AirlineLogoEntry> entries)
{
    public static readonly AirlineLogoSnapshot Empty = new([]);

    // (airline code, size name, purpose) to the entry. Built once, so the same answer is the same instance and compares equal.
    private readonly Dictionary<(string Code, string Size, string Purpose), ResourceLogo> _entries = entries.ToDictionary(
        e => (e.AirlineCode.ToUpperInvariant(), e.SizeName.ToLowerInvariant(), e.Purpose.ToUpperInvariant()),
        e => new ResourceLogo(e.Purpose.Length > 0 ? e.Purpose : null, e.DefaultText, e.IsText ? e.Texts : null));

    /// <summary>
    /// The entry for this airline and size name, the one with the purpose first and then the one without. Null when there is none, so the screen keeps
    /// its old way of showing the logo. <see cref="ResourceLogo.Purpose"/> is only set when the entry with the purpose answered.
    /// </summary>
    public ResourceLogo? Find(string? airlineCode, string size, string? purpose)
    {
        if (string.IsNullOrWhiteSpace(airlineCode) || _entries.Count == 0)
            return null;

        var code = airlineCode.Trim().ToUpperInvariant();
        var sizeKey = size.ToLowerInvariant();
        var purposeKey = purpose?.Trim().ToUpperInvariant();
        if (!string.IsNullOrEmpty(purposeKey) && _entries.TryGetValue((code, sizeKey, purposeKey), out var exact))
            return exact;

        return _entries.TryGetValue((code, sizeKey, string.Empty), out var normal) ? normal : null;
    }
}

public sealed record AirlineLogoEntry(string AirlineCode, string SizeName, string Purpose, bool IsText, string? DefaultText, IReadOnlyDictionary<string, string> Texts);

/// <summary>The entries of every tenant, cached for the data sets (which are built without a database call). A singleton.</summary>
public interface IAirlineLogoDirectory
{
    Task<AirlineLogoSnapshot> GetAsync(string tenantId, CancellationToken ct);

    void Invalidate(string tenantId);
}

public sealed class AirlineLogoDirectory(IFidsDbContextFactory dbFactory, ITenantStore tenantStore, TimeProvider clock) : IAirlineLogoDirectory
{
    // Another instance, or a change made while no one invalidated, shows up after this.
    private static readonly TimeSpan _lifetime = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<string, (DateTimeOffset LoadedAt, AirlineLogoSnapshot Snapshot)> _cache = new(StringComparer.OrdinalIgnoreCase);

    public async Task<AirlineLogoSnapshot> GetAsync(string tenantId, CancellationToken ct)
    {
        if (_cache.TryGetValue(tenantId, out var cached) && clock.GetUtcNow() - cached.LoadedAt < _lifetime)
            return cached.Snapshot;

        var snapshot = await LoadAsync(tenantId, ct);
        _cache[tenantId] = (clock.GetUtcNow(), snapshot);
        return snapshot;
    }

    public void Invalidate(string tenantId) => _cache.TryRemove(tenantId, out _);

    private async Task<AirlineLogoSnapshot> LoadAsync(string tenantId, CancellationToken ct)
    {
        var tenant = await tenantStore.FindAsync(tenantId, ct);
        var connectionString = tenant is { IsActive: true } ? tenant.GetSettingValue(TenantInterfaceSettingConst.FidsConnectionStringKey) : null;
        if (connectionString is null)
            return AirlineLogoSnapshot.Empty;

        await using var db = dbFactory.Create(connectionString);
        // Only the entries that change what a screen shows: texts, and images that have a purpose.
        var rows = await db.AirlineLogoSet.AsNoTracking()
            .Where(l => l.Kind == AirlineLogoKind.Text || l.Purpose != "")
            .Select(l => new
            {
                l.AirlineCode,
                l.SizeName,
                l.Purpose,
                l.Kind,
                l.DefaultText,
                Texts = l.Texts.Select(t => new { t.LanguageCode, t.Text }).ToList(),
            })
            .ToListAsync(ct);

        return new AirlineLogoSnapshot(rows.Select(r => new AirlineLogoEntry(
            r.AirlineCode, r.SizeName, r.Purpose, r.Kind == AirlineLogoKind.Text, r.DefaultText,
            r.Texts.ToDictionary(t => t.LanguageCode, t => t.Text))));
    }
}
