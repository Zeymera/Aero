using Aero.Fids.Application.Persistence;
using Aero.Shared.Application.Tenancy;
using Aero.Shared.Domain;
using Microsoft.EntityFrameworkCore;

namespace Aero.Fids.Application.AirlineLogos;

public sealed record AirlineLogoContent(byte[] Data, string ContentType, string Checksum, DateTimeOffset UploadedAt);

/// <summary>Reads logos of any tenant for the anonymous image endpoint. A singleton: the tenant comes per call, like <c>IPublicSignageReader</c>.</summary>
public interface IAirlineLogoReader
{
    /// <summary>The logo stored for exactly this airline code and size name (any letter case), or null when there is none or the tenant has no FIDS database.</summary>
    Task<AirlineLogoContent?> FindAsync(string tenantId, string airlineCode, string sizeName, CancellationToken ct);
}

public sealed class AirlineLogoReader(IFidsDbContextFactory dbFactory, ITenantStore tenantStore) : IAirlineLogoReader
{
    public async Task<AirlineLogoContent?> FindAsync(string tenantId, string airlineCode, string sizeName, CancellationToken ct)
    {
        var code = AirlineLogoRules.NormalizeCode(airlineCode);
        var size = AirlineLogoRules.NormalizeSize(sizeName);
        if (code is null || size is null)
            return null;

        var tenant = await tenantStore.FindAsync(tenantId, ct);
        var connectionString = tenant is { IsActive: true } ? tenant.GetSettingValue(TenantInterfaceSettingConst.FidsConnectionStringKey) : null;
        if (connectionString is null)
            return null;

        await using var db = dbFactory.Create(connectionString);
        return await db.AirlineLogoSet.AsNoTracking()
            .Where(l => l.AirlineCode == code && l.SizeName == size)
            .Select(l => new AirlineLogoContent(l.ImageData, l.ContentType, l.Checksum, l.UploadedAt))
            .FirstOrDefaultAsync(ct);
    }
}
