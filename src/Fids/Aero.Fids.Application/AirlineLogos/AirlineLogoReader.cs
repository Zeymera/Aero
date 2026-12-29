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
}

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

    private static Task<AirlineLogoContent?> FindRowAsync(IFidsDbContext db, string code, string size, string purpose, CancellationToken ct) =>
        db.AirlineLogoSet.AsNoTracking()
            .Where(l => l.AirlineCode == code && l.SizeName == size && l.Purpose == purpose && l.Kind == Aero.Fids.Domain.AirlineLogos.AirlineLogoKind.Image)
            .Select(l => new AirlineLogoContent(l.ImageData, l.ContentType, l.Checksum, l.UploadedAt, l.Purpose))
            .FirstOrDefaultAsync(ct);
}
