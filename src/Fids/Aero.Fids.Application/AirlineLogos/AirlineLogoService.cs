using System.Security.Cryptography;
using Aero.Fids.Application.Persistence;
using Aero.Fids.Contracts.Responses;
using Aero.Fids.Domain;
using Aero.Fids.Domain.AirlineLogos;
using Microsoft.EntityFrameworkCore;

namespace Aero.Fids.Application.AirlineLogos;

public sealed class AirlineLogoService(IFidsDbContext db, TimeProvider clock) : IAirlineLogoService
{
    public async Task<IReadOnlyList<AirlineLogoResponse>> ListAsync(CancellationToken ct) =>
        await db.AirlineLogoSet.AsNoTracking()
            .OrderBy(l => l.AirlineCode).ThenBy(l => l.SizeName)
            .Select(l => new AirlineLogoResponse(
                l.AirlineCode, l.SizeName, l.ContentType, l.Width, l.Height, l.ImageData.Length, l.Checksum, l.UploadedAt, l.UploadedBy))
            .ToListAsync(ct);

    public async Task<AirlineLogoUploadResult> UploadAsync(string airlineCode, string sizeName, byte[] data, string uploadedBy, CancellationToken ct)
    {
        var code = AirlineLogoRules.RequireCode(airlineCode);
        var size = AirlineLogoRules.RequireSize(sizeName);
        var info = AirlineLogoInspector.Inspect(data);
        var checksum = Convert.ToHexStringLower(SHA256.HashData(data));
        var now = clock.GetUtcNow();
        var user = string.IsNullOrWhiteSpace(uploadedBy) ? "unknown" : uploadedBy.Trim();

        var logo = await db.AirlineLogoSet.FirstOrDefaultAsync(l => l.AirlineCode == code && l.SizeName == size, ct);
        var replaced = logo is not null;
        if (logo is null)
        {
            logo = AirlineLogo.Create(code, size, info.ContentType, data, info.Width, info.Height, checksum, now, user);
            db.AirlineLogoSet.Add(logo);
        }
        else
            logo.Replace(info.ContentType, data, info.Width, info.Height, checksum, now, user);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException) when (!replaced)
        {
            // Another upload for the same code and size name won the unique key between the read and the insert.
            db.AirlineLogoSet.Local.Clear();
            throw new FidsValidationException($"A logo for {code} / {size} was uploaded at the same time. Upload again to replace it.");
        }

        return new AirlineLogoUploadResult(
            new AirlineLogoResponse(logo.AirlineCode, logo.SizeName, logo.ContentType, logo.Width, logo.Height, data.Length, checksum, now, user), replaced);
    }

    public async Task<bool> DeleteAsync(string airlineCode, string sizeName, CancellationToken ct)
    {
        var code = AirlineLogoRules.NormalizeCode(airlineCode);
        var size = AirlineLogoRules.NormalizeSize(sizeName);
        if (code is null || size is null)
            return false;

        var logo = await db.AirlineLogoSet.FirstOrDefaultAsync(l => l.AirlineCode == code && l.SizeName == size, ct);
        if (logo is null)
            return false;

        db.AirlineLogoSet.Remove(logo);
        await db.SaveChangesAsync(ct);
        return true;
    }
}
