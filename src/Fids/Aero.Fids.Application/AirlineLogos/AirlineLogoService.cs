using System.Security.Cryptography;
using Aero.Fids.Application.Persistence;
using Aero.Fids.Contracts.Responses;
using Aero.Fids.Domain;
using Aero.Fids.Domain.AirlineLogos;
using Aero.Fids.Domain.Settings;
using Aero.Shared.Application.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Aero.Fids.Application.AirlineLogos;

// The directory is told when an entry changes, so the counter logo lookup of the screens is read again; both it and the tenant are optional for code without screens.
public sealed class AirlineLogoService(IFidsDbContext db, TimeProvider clock, IAirlineLogoDirectory? directory = null, ITenantContext? tenant = null) : IAirlineLogoService
{
    public async Task<IReadOnlyList<AirlineLogoResponse>> ListAsync(CancellationToken ct)
    {
        var rows = await db.AirlineLogoSet.AsNoTracking()
            .OrderBy(l => l.AirlineCode).ThenBy(l => l.SizeName).ThenBy(l => l.Purpose)
            .Select(l => new
            {
                l.AirlineCode,
                l.SizeName,
                l.Purpose,
                l.Kind,
                l.ContentType,
                l.Width,
                l.Height,
                Bytes = l.ImageData.Length,
                l.Checksum,
                l.DefaultText,
                l.UploadedAt,
                l.UploadedBy,
                Texts = l.Texts.Select(t => new { t.LanguageCode, t.Text }).ToList(),
            })
            .ToListAsync(ct);

        return [.. rows.Select(l => new AirlineLogoResponse(
            l.AirlineCode, l.SizeName, l.ContentType, l.Width, l.Height, l.Bytes, l.Checksum, l.UploadedAt, l.UploadedBy,
            l.Purpose, KindName(l.Kind), l.DefaultText,
            l.Kind == AirlineLogoKind.Text ? l.Texts.OrderBy(t => t.LanguageCode, StringComparer.Ordinal).ToDictionary(t => t.LanguageCode, t => t.Text) : null))];
    }

    public async Task<AirlineLogoUploadResult> UploadAsync(string airlineCode, string sizeName, string? purpose, byte[] data, string uploadedBy, CancellationToken ct)
    {
        var code = AirlineLogoRules.RequireCode(airlineCode);
        var size = AirlineLogoRules.RequireSize(sizeName);
        var purposeKey = AirlineLogoRules.RequirePurpose(purpose);
        var info = AirlineLogoInspector.Inspect(data);
        var checksum = Convert.ToHexStringLower(SHA256.HashData(data));
        var now = clock.GetUtcNow();
        var user = UserName(uploadedBy);

        var logo = await FindAsync(code, size, purposeKey, ct);
        var replaced = logo is not null;
        if (logo is null)
        {
            logo = AirlineLogo.CreateImage(code, size, purposeKey, info.ContentType, data, info.Width, info.Height, checksum, now, user);
            db.AirlineLogoSet.Add(logo);
        }
        else
            logo.ReplaceWithImage(info.ContentType, data, info.Width, info.Height, checksum, now, user);

        await SaveAsync(logo, replaced, ct);
        return new AirlineLogoUploadResult(
            new AirlineLogoResponse(code, size, info.ContentType, info.Width, info.Height, data.Length, checksum, now, user, purposeKey), replaced);
    }

    public async Task<AirlineLogoUploadResult> SaveTextAsync(
        string airlineCode, string sizeName, string? purpose, string defaultText, IReadOnlyDictionary<string, string>? texts, string uploadedBy, CancellationToken ct)
    {
        var code = AirlineLogoRules.RequireCode(airlineCode);
        var size = AirlineLogoRules.RequireSize(sizeName);
        var purposeKey = AirlineLogoRules.RequirePurpose(purpose);
        var fallback = AirlineLogoRules.NormalizeText(defaultText)
            ?? throw new FidsValidationException($"Give the default text, 1 to {AirlineLogo.MaxTextLength} characters.");
        var perLanguage = await NormalizeTextsAsync(texts, ct);
        var now = clock.GetUtcNow();
        var user = UserName(uploadedBy);

        var logo = await FindAsync(code, size, purposeKey, ct);
        var replaced = logo is not null;
        if (logo is null)
        {
            logo = AirlineLogo.CreateText(code, size, purposeKey, fallback, perLanguage, now, user);
            db.AirlineLogoSet.Add(logo);
        }
        else
            logo.ReplaceWithText(fallback, perLanguage, now, user);

        await SaveAsync(logo, replaced, ct);
        return new AirlineLogoUploadResult(new AirlineLogoResponse(code, size, "", 0, 0, 0, "", now, user, purposeKey, "text", fallback, perLanguage), replaced);
    }

    public async Task<bool> DeleteAsync(string airlineCode, string sizeName, string? purpose, CancellationToken ct)
    {
        var code = AirlineLogoRules.NormalizeCode(airlineCode);
        var size = AirlineLogoRules.NormalizeSize(sizeName);
        var purposeKey = AirlineLogoRules.NormalizePurpose(purpose);
        if (code is null || size is null || purposeKey is null)
            return false;

        var logo = await FindAsync(code, size, purposeKey, ct);
        if (logo is null)
            return false;

        db.AirlineLogoSet.Remove(logo);
        await db.SaveChangesAsync(ct);
        Changed();
        return true;
    }

    private Task<AirlineLogo?> FindAsync(string code, string size, string purpose, CancellationToken ct) =>
        db.AirlineLogoSet.Include(l => l.Texts).FirstOrDefaultAsync(l => l.AirlineCode == code && l.SizeName == size && l.Purpose == purpose, ct);

    private async Task SaveAsync(AirlineLogo logo, bool replaced, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException) when (!replaced)
        {
            // Another save for the same code, size name and purpose won the unique key between the read and the insert.
            db.AirlineLogoSet.Local.Clear();
            throw new FidsValidationException($"A logo for {logo.AirlineCode} / {logo.SizeName}{(logo.Purpose.Length > 0 ? " / " + logo.Purpose : "")} was saved at the same time. Save again to replace it.");
        }

        Changed();
    }

    private void Changed()
    {
        if (directory is not null && tenant?.TenantId is { Length: > 0 } tenantId)
            directory.Invalidate(tenantId);
    }

    // Language codes in the stored form, each one a language of the airport; blank values are left out.
    private async Task<Dictionary<string, string>> NormalizeTextsAsync(IReadOnlyDictionary<string, string>? texts, CancellationToken ct)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (texts is null)
            return result;

        var known = (await db.ScreenLanguageSet.AsNoTracking().Select(l => l.Code).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        foreach (var (language, text) in texts)
        {
            if (string.IsNullOrWhiteSpace(text))
                continue;

            var code = ScreenLanguage.NormalizeCode(language);
            if (code is null || !known.Contains(code))
                throw new FidsValidationException($"'{language}' is not a screen language of this airport.");

            result[code] = AirlineLogoRules.NormalizeText(text)
                ?? throw new FidsValidationException($"The text for {code} has to be 1 to {AirlineLogo.MaxTextLength} characters without control characters.");
        }

        return result;
    }

    private static string UserName(string uploadedBy) => string.IsNullOrWhiteSpace(uploadedBy) ? "unknown" : uploadedBy.Trim();

    public static string KindName(AirlineLogoKind kind) => kind == AirlineLogoKind.Text ? "text" : "image";
}
