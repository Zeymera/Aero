using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Aero.Fids.Application.AirlineLogos;
using Aero.Fids.Domain.Contracts;
using Aero.Shared.Application.Tenancy;
using Aero.Shared.Domain;
using Microsoft.Net.Http.Headers;

namespace Aero.Fids.Web.Endpoints.Images;

public sealed record FidsImageOptions(string? AirlineImagesBasePath);

public static class AirlineImageEndpoints
{
    private static readonly Regex _segmentPattern = new("^[A-Za-z0-9_-]{1,20}$", RegexOptions.Compiled);
    private static readonly string[] _extensions = [".png", ".jpg", ".jpeg", ".svg", ".webp"];

    public static IEndpointRouteBuilder MapAirlineImageEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/images/airlines/{code}/{size}", ServeAsync);
        app.MapGet("/images/airlines/{code}", CatalogOfAsync);
        app.MapGet("/images/airlines", CatalogAsync);
        return app;
    }

    /// <summary>One entry of the catalog. <c>Url</c> is the image address (relative, with <c>?purpose=</c> when there is one); null for a text entry, which has no image.</summary>
    public sealed record AirlineLogoCatalogItem(
        string AirlineCode, string Size, string Purpose, string Kind, int Width, int Height,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Url,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DefaultText,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Texts);

    public sealed record AirlineLogoCatalog(IReadOnlyList<AirlineLogoCatalogItem> Logos);

    private const int _maxCatalogCodes = 100;

    /// <summary>The entries of one airline: size, purpose, kind, size in pixels, the image URL and the texts per language. An airline without entries answers with an empty list.</summary>
    internal static async Task<IResult> CatalogOfAsync(
        string code, HttpContext ctx, IAirlineLogoReader reader, ITenantStore tenantStore, CancellationToken ct)
    {
        if (!_segmentPattern.IsMatch(code))
            return Results.NotFound();

        return await BuildCatalogAsync([code], ctx, reader, tenantStore, ct);
    }

    /// <summary>The entries of the airlines in <c>?codes=KL,TK</c> (at most 100), or of every airline when there is no <c>codes</c>.</summary>
    internal static async Task<IResult> CatalogAsync(HttpContext ctx, IAirlineLogoReader reader, ITenantStore tenantStore, CancellationToken ct)
    {
        var raw = ctx.Request.Query["codes"].ToString();
        if (string.IsNullOrWhiteSpace(raw))
            return await BuildCatalogAsync(null, ctx, reader, tenantStore, ct);

        var codes = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (codes.Length > _maxCatalogCodes || codes.Any(c => !_segmentPattern.IsMatch(c)))
            return Results.BadRequest();

        return await BuildCatalogAsync(codes, ctx, reader, tenantStore, ct);
    }

    private static async Task<IResult> BuildCatalogAsync(
        IReadOnlyCollection<string>? codes, HttpContext ctx, IAirlineLogoReader reader, ITenantStore tenantStore, CancellationToken ct)
    {
        var tenantId = await ResolveTenantAsync(ctx, tenantStore, ct);
        if (tenantId is null || await reader.ListAsync(tenantId, codes, ct) is not { } entries)
            return Results.NotFound();

        ctx.Response.Headers.CacheControl = "public, max-age=60";
        var items = entries.Select(e => new AirlineLogoCatalogItem(
            e.AirlineCode, e.SizeName, e.Purpose, e.IsText ? "text" : "image", e.Width, e.Height,
            e.IsText ? null : ImageUrl(e), e.IsText ? e.DefaultText : null, e.IsText ? e.Texts : null)).ToList();
        return Results.Json(new AirlineLogoCatalog(items));
    }

    // The checksum makes a replaced image a new address.
    private static string ImageUrl(AirlineLogoCatalogEntry e) =>
        $"/images/airlines/{Uri.EscapeDataString(e.AirlineCode)}/{Uri.EscapeDataString(e.SizeName)}?"
        + (e.Purpose.Length > 0 ? $"purpose={Uri.EscapeDataString(e.Purpose)}&" : "")
        + $"v={e.Checksum[..Math.Min(12, e.Checksum.Length)]}";

    /// <summary>
    /// The logo of an airline for a size name and an optional <c>?purpose=</c>: the exact (code, size, purpose) in the FIDS database of the tenant, then (code, size) without purpose, then the old disk folder
    /// (<c>Fids:AirlineImagesPath</c>), then 404 (the screens hide the image on a 404).
    /// </summary>
    internal static async Task<IResult> ServeAsync(
        string code, string size, HttpContext ctx, FidsImageOptions options, IAirlineLogoReader reader, ITenantStore tenantStore, CancellationToken ct)
    {
        if (!_segmentPattern.IsMatch(code) || !_segmentPattern.IsMatch(size))
            return Results.NotFound();

        var tenantId = await ResolveTenantAsync(ctx, tenantStore, ct);
        if (tenantId is not null && await reader.FindAsync(tenantId, code, size, ctx.Request.Query["purpose"].ToString(), ct) is { } logo)
        {
            SetImageHeaders(ctx, logo.ContentType, 3600);
            // The ETag is the checksum of the bytes (and the purpose of the row), so a replaced logo is fetched again as soon as the cache revalidates.
            // The purpose is in the URL, so every purpose is its own cache entry.
            return Results.File(logo.Data, logo.ContentType, lastModified: logo.UploadedAt, entityTag: new EntityTagHeaderValue($"\"{logo.ETag}\""));
        }

        return FromDisk(code, size, ctx, options);
    }

    private static IResult FromDisk(string code, string size, HttpContext ctx, FidsImageOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.AirlineImagesBasePath))
            return Results.NotFound();

        foreach (var ext in _extensions)
        {
            var path = Path.Combine(options.AirlineImagesBasePath, code.ToUpperInvariant(), size.ToLowerInvariant() + ext);
            if (!File.Exists(path))
                continue;

            var contentType = ContentTypeFor(ext);
            SetImageHeaders(ctx, contentType, 43200);
            return Results.File(path, contentType);
        }

        return Results.NotFound();
    }

    // The image is public. nosniff and the sandboxed policy keep an SVG opened by itself from running anything.
    private static void SetImageHeaders(HttpContext ctx, string contentType, int maxAgeSeconds)
    {
        ctx.Response.Headers.CacheControl = $"public, max-age={maxAgeSeconds}";
        ctx.Response.Headers.XContentTypeOptions = "nosniff";
        if (contentType == AirlineLogoInspector.Svg)
            ctx.Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; sandbox";
    }

    /// <summary>
    /// Which airport a logo request is for. In this order: the signed-in user's tenant (the admin page), <c>?tenant=</c> (a screen design adds it: design pages are
    /// served with <c>Referrer-Policy: no-referrer</c>, so their images carry no Referer), the <c>tenant</c> of the page that sent the request (Referer; pages that
    /// are not designs, such as the admin pages), and the only active tenant that has a FIDS database. With several such tenants and none of these, there is no tenant (404).
    /// </summary>
    internal static async Task<string?> ResolveTenantAsync(HttpContext ctx, ITenantStore tenantStore, CancellationToken ct)
    {
        var candidate = ctx.User.FindFirst(FidsClaimTypes.Tenant)?.Value;
        if (string.IsNullOrEmpty(candidate))
            candidate = ctx.Request.Query["tenant"].ToString();
        if (string.IsNullOrEmpty(candidate) && Uri.TryCreate(ctx.Request.Headers.Referer.ToString(), UriKind.Absolute, out var referer))
            candidate = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(referer.Query).TryGetValue("tenant", out var fromReferer) ? fromReferer.ToString() : null;

        if (!string.IsNullOrEmpty(candidate))
        {
            var tenant = await tenantStore.FindAsync(candidate, ct);
            return tenant is { IsActive: true } && HasFids(tenant) ? tenant.Id : null;
        }

        var withFids = (await tenantStore.GetActiveTenantsAsync(ct)).Where(HasFids).Take(2).ToList();
        return withFids.Count == 1 ? withFids[0].Id : null;
    }

    private static bool HasFids(Aero.Shared.Contracts.Tenancy.TenantInfo tenant) =>
        tenant.GetSettingValue(TenantInterfaceSettingConst.FidsConnectionStringKey) is not null;

    private static string ContentTypeFor(string ext) => ext switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".svg" => "image/svg+xml",
        ".webp" => "image/webp",
        _ => "application/octet-stream",
    };
}
