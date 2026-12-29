using Aero.Fids.Application.Persistence;
using Aero.Shared.Application.Tenancy;
using Aero.Shared.Domain;
using Microsoft.EntityFrameworkCore;

namespace Aero.Fids.Application.AirlineLogos;

/// <summary>One image as found. <c>Purpose</c> is the purpose of the row that answered: empty when the normal logo did, also for a request with a purpose.</summary>
public sealed record AirlineLogoContent(byte[] Data, string ContentType, string Checksum, DateTimeOffset UploadedAt, string Purpose = "")
{
    /// <summary>The ETag value: the checksum of the bytes, and for a row with a purpose the purpose too, so every resolved row has its own.</summary>
    public string ETag => Purpose.Length == 0 ? Checksum : $"{Checksum}.{Purpose.ToLowerInvariant()}";
}

/// <summary>Reads logos of any tenant for the anonymous image endpoint. A singleton: the tenant comes per call, like <c>IPublicSignageReader</c>.</summary>
public interface IAirlineLogoReader
{
    /// <summary>
    /// The image stored for this airline code, size name (any letter case) and purpose; when there is none for the purpose (or none was asked), the one with
    /// the empty purpose. Text entries have no image and are skipped. Null when there is none or the tenant has no FIDS database.
    /// </summary>
    Task<AirlineLogoContent?> FindAsync(string tenantId, string airlineCode, string sizeName, string? purpose, CancellationToken ct);

    /// <summary>
    /// The entries (without image bytes) of the given airlines, or of every airline when <paramref name="airlineCodes"/> is null, ordered by code, size and purpose.
    /// Codes that are not usable are ignored. Null when the tenant has no FIDS database.
    /// </summary>
    Task<IReadOnlyList<AirlineLogoCatalogEntry>?> ListAsync(string tenantId, IReadOnlyCollection<string>? airlineCodes, CancellationToken ct);
}

/// <summary>One entry as the catalog lists it. <c>Width</c> and <c>Height</c> are 0 and <c>Checksum</c> empty for a text entry.</summary>
public sealed record AirlineLogoCatalogEntry(
    string AirlineCode, string SizeName, string Purpose, bool IsText, int Width, int Height, string Checksum, string? DefaultText, IReadOnlyDictionary<string, string> Texts);

public sealed class AirlineLogoReader(IFidsDbContextFactory dbFactory, ITenantStore tenantStore) : IAirlineLogoReader
{
    public async Task<AirlineLogoContent?> FindAsync(string tenantId, string airlineCode, string sizeName, string? purpose, CancellationToken ct)
    {
        var code = AirlineLogoRules.NormalizeCode(airlineCode);
        var size = AirlineLogoRules.NormalizeSize(sizeName);
        // A purpose that cannot be stored is not an error for a screen: it gets the normal logo.
        var purposeKey = AirlineLogoRules.NormalizePurpose(purpose) ?? string.Empty;
        if (code is null || size is null)
            return null;

        var tenant = await tenantStore.FindAsync(tenantId, ct);
        var connectionString = tenant is { IsActive: true } ? tenant.GetSettingValue(TenantInterfaceSettingConst.FidsConnectionStringKey) : null;
        if (connectionString is null)
            return null;

        await using var db = dbFactory.Create(connectionString);
        if (purposeKey.Length > 0 && await FindRowAsync(db, code, size, purposeKey, ct) is { } exact)
            return exact;

        return await FindRowAsync(db, code, size, string.Empty, ct);
    }

    public async Task<IReadOnlyList<AirlineLogoCatalogEntry>?> ListAsync(string tenantId, IReadOnlyCollection<string>? airlineCodes, CancellationToken ct)
    {
        var codes = airlineCodes?.Select(AirlineLogoRules.NormalizeCode).OfType<string>().Distinct().ToList();
        var tenant = await tenantStore.FindAsync(tenantId, ct);
        var connectionString = tenant is { IsActive: true } ? tenant.GetSettingValue(TenantInterfaceSettingConst.FidsConnectionStringKey) : null;
        if (connectionString is null)
            return null;
        if (codes is { Count: 0 })
            return [];

        await using var db = dbFactory.Create(connectionString);
        var query = db.AirlineLogoSet.AsNoTracking();
        if (codes is not null)
            query = query.Where(l => codes.Contains(l.AirlineCode));

        var rows = await query
            .OrderBy(l => l.AirlineCode).ThenBy(l => l.SizeName).ThenBy(l => l.Purpose)
            .Select(l => new
            {
                l.AirlineCode,
                l.SizeName,
                l.Purpose,
                l.Kind,
                l.Width,
                l.Height,
                l.Checksum,
                l.DefaultText,
                Texts = l.Texts.Select(t => new { t.LanguageCode, t.Text }).ToList(),
            })
            .ToListAsync(ct);

        return [.. rows.Select(r => new AirlineLogoCatalogEntry(
            r.AirlineCode, r.SizeName, r.Purpose, r.Kind == Aero.Fids.Domain.AirlineLogos.AirlineLogoKind.Text, r.Width, r.Height, r.Checksum, r.DefaultText,
            r.Texts.OrderBy(t => t.LanguageCode, StringComparer.Ordinal).ToDictionary(t => t.LanguageCode, t => t.Text)))];
    }

    private static Task<AirlineLogoContent?> FindRowAsync(IFidsDbContext db, string code, string size, string purpose, CancellationToken ct) =>
        db.AirlineLogoSet.AsNoTracking()
            .Where(l => l.AirlineCode == code && l.SizeName == size && l.Purpose == purpose && l.Kind == Aero.Fids.Domain.AirlineLogos.AirlineLogoKind.Image)
            .Select(l => new AirlineLogoContent(l.ImageData, l.ContentType, l.Checksum, l.UploadedAt, l.Purpose))
            .FirstOrDefaultAsync(ct);
}
