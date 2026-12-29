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
        return app;
    }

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
    /// The screens ask for a logo with a plain image URL, so the request does not have to name the tenant. In this order: the signed-in user's tenant (the admin page),
    /// <c>?tenant=</c>, the <c>tenant</c> of the screen page that sent the request (Referer), and the only active tenant that has a FIDS database.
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
