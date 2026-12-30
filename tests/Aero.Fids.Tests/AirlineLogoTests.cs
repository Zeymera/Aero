using System.Text;
using Aero.Fids.Application.AirlineLogos;
using Aero.Fids.Application.Persistence;
using Aero.Fids.Domain;
using Aero.Fids.Domain.Contracts;
using Aero.Fids.Infrastructure.Persistence;
using Aero.Fids.Web.Endpoints.Images;
using Aero.Shared.Application.Tenancy;
using Aero.Shared.Contracts.Tenancy;
using Aero.Shared.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;

namespace Aero.Fids.Tests;

public class AirlineLogoTests
{
    private const string _tenantA = "LTBA";
    private const string _tenantB = "ZZZZ";

    // ---- image bytes: only the headers the inspector reads ----

    private static byte[] Png(int width, int height)
    {
        var d = new byte[33];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(d, 0);
        d[11] = 13;
        "IHDR"u8.CopyTo(d.AsSpan(12));
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(d.AsSpan(16), (uint)width);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(d.AsSpan(20), (uint)height);
        return d;
    }

    private static byte[] Jpeg(int width, int height)
    {
        // SOI, APP0 (16 bytes), SOF0 with the size.
        List<byte> d = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, .. new byte[14], 0xFF, 0xC0, 0x00, 0x11, 0x08,
            (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 0x03, .. new byte[9]];
        return [.. d];
    }

    private static byte[] WebPExtended(int width, int height)
    {
        var d = new byte[40];
        "RIFF"u8.CopyTo(d); "WEBP"u8.CopyTo(d.AsSpan(8)); "VP8X"u8.CopyTo(d.AsSpan(12));
        var w = width - 1; var h = height - 1;
        d[24] = (byte)w; d[25] = (byte)(w >> 8); d[26] = (byte)(w >> 16);
        d[27] = (byte)h; d[28] = (byte)(h >> 8); d[29] = (byte)(h >> 16);
        return d;
    }

    private static byte[] WebPLossless(int width, int height)
    {
        var d = new byte[40];
        "RIFF"u8.CopyTo(d); "WEBP"u8.CopyTo(d.AsSpan(8)); "VP8L"u8.CopyTo(d.AsSpan(12));
        d[20] = 0x2F;
        var bits = (uint)(width - 1) | (uint)(height - 1) << 14;
        BitConverter.GetBytes(bits).CopyTo(d, 21);
        return d;
    }

    private static byte[] WebPLossy(int width, int height)
    {
        var d = new byte[40];
        "RIFF"u8.CopyTo(d); "WEBP"u8.CopyTo(d.AsSpan(8)); "VP8 "u8.CopyTo(d.AsSpan(12));
        d[23] = 0x9D; d[24] = 0x01; d[25] = 0x2A;
        BitConverter.GetBytes((ushort)width).CopyTo(d, 26);
        BitConverter.GetBytes((ushort)height).CopyTo(d, 28);
        return d;
    }

    private static byte[] Svg(string body, string attributes = "width=\"120\" height=\"40\"") =>
        Encoding.UTF8.GetBytes($"<svg xmlns=\"http://www.w3.org/2000/svg\" {attributes}>{body}</svg>");

    // ---- validation: types and sizes ----

    [Fact]
    public void Dimensions_are_read_from_the_file_headers()
    {
        Assert.Equal(new AirlineLogoImageInfo(AirlineLogoInspector.Png, 300, 100), AirlineLogoInspector.Inspect(Png(300, 100)));
        Assert.Equal(new AirlineLogoImageInfo(AirlineLogoInspector.Jpeg, 640, 480), AirlineLogoInspector.Inspect(Jpeg(640, 480)));
        Assert.Equal(new AirlineLogoImageInfo(AirlineLogoInspector.WebP, 200, 50), AirlineLogoInspector.Inspect(WebPExtended(200, 50)));
        Assert.Equal(new AirlineLogoImageInfo(AirlineLogoInspector.WebP, 120, 60), AirlineLogoInspector.Inspect(WebPLossless(120, 60)));
        Assert.Equal(new AirlineLogoImageInfo(AirlineLogoInspector.WebP, 90, 30), AirlineLogoInspector.Inspect(WebPLossy(90, 30)));
        Assert.Equal(new AirlineLogoImageInfo(AirlineLogoInspector.Svg, 120, 40), AirlineLogoInspector.Inspect(Svg("<rect width=\"1\" height=\"1\"/>")));
    }

    [Fact]
    public void Svg_without_width_and_height_takes_its_size_from_the_viewBox()
    {
        var info = AirlineLogoInspector.Inspect(Svg("<path d=\"M0 0\"/>", "viewBox=\"0 0 512 128\""));

        Assert.Equal((512, 128), (info.Width, info.Height));
    }

    [Fact]
    public void Svg_without_any_size_is_rejected()
    {
        Assert.Throws<FidsValidationException>(() => AirlineLogoInspector.Inspect(Svg("<rect/>", "")));
        Assert.Throws<FidsValidationException>(() => AirlineLogoInspector.Inspect(Svg("<rect/>", "width=\"100%\" height=\"100%\"")));
    }

    [Fact]
    public void The_largest_allowed_dimension_is_accepted_and_one_more_is_not()
    {
        Assert.Equal(2048, AirlineLogoInspector.Inspect(Png(2048, 10)).Width);

        var ex = Assert.Throws<FidsValidationException>(() => AirlineLogoInspector.Inspect(Png(2049, 10)));
        Assert.Contains("2049", ex.Message);
        Assert.Throws<FidsValidationException>(() => AirlineLogoInspector.Inspect(Jpeg(10, 4000)));
        Assert.Throws<FidsValidationException>(() => AirlineLogoInspector.Inspect(Svg("", "width=\"5000\" height=\"10\"")));
    }

    [Fact]
    public void A_file_over_one_megabyte_is_rejected()
    {
        var big = new byte[AirlineLogoRules.MaxFileBytes + 1];
        Png(10, 10).CopyTo(big, 0);

        Assert.Throws<FidsValidationException>(() => AirlineLogoInspector.Inspect(big));
        var atLimit = new byte[AirlineLogoRules.MaxFileBytes];
        Png(10, 10).CopyTo(atLimit, 0);
        Assert.Equal(10, AirlineLogoInspector.Inspect(atLimit).Width);
    }

    [Theory]
    [InlineData("")]
    [InlineData("GIF89a-not-allowed")]
    [InlineData("<html><body>hi</body></html>")]
    [InlineData("just text")]
    public void Other_types_and_empty_files_are_rejected(string content) =>
        Assert.Throws<FidsValidationException>(() => AirlineLogoInspector.Inspect(Encoding.UTF8.GetBytes(content)));

    [Fact]
    public void A_damaged_png_or_jpeg_is_rejected()
    {
        var png = Png(10, 10);
        "XXXX"u8.CopyTo(png.AsSpan(12));
        Assert.Throws<FidsValidationException>(() => AirlineLogoInspector.Inspect(png));
        Assert.Throws<FidsValidationException>(() => AirlineLogoInspector.Inspect([0xFF, 0xD8, 0xFF, 0xDA, 0, 2, 0, 0, 0, 0, 0, 0]));
    }

    // ---- validation: SVG safety (rejected, never rewritten) ----

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("<g onload=\"alert(1)\"/>")]
    [InlineData("<rect onclick=\"x()\" width=\"1\" height=\"1\"/>")]
    [InlineData("<a href=\"https://evil.example/x\"><rect/></a>")]
    [InlineData("<a href=\"javascript:alert(1)\"><rect/></a>")]
    [InlineData("<image href=\"data:image/png;base64,AAAA\"/>")]
    [InlineData("<use xmlns:xlink=\"http://www.w3.org/1999/xlink\" xlink:href=\"other.svg#a\"/>")]
    [InlineData("<foreignObject><div xmlns=\"http://www.w3.org/1999/xhtml\">x</div></foreignObject>")]
    [InlineData("<rect style=\"fill:url(http://evil.example/p)\"/>")]
    [InlineData("<rect fill=\"url(https://evil.example/p)\"/>")]
    [InlineData("<style>@import url(https://evil.example/a.css);</style>")]
    [InlineData("<style>rect{fill:url(\"http://evil.example/x\")}</style>")]
    [InlineData("<set attributeName=\"href\" to=\"javascript:alert(1)\"/>")]
    [InlineData("<iframe src=\"x\"/>")]
    public void Svg_with_script_handlers_or_outside_references_is_rejected(string body) =>
        Assert.Throws<FidsValidationException>(() => AirlineLogoInspector.Inspect(Svg(body)));

    [Fact]
    public void Svg_with_a_doctype_or_entities_is_rejected()
    {
        var xml = "<?xml version=\"1.0\"?><!DOCTYPE svg [<!ENTITY a \"aaaa\">]><svg xmlns=\"http://www.w3.org/2000/svg\" width=\"10\" height=\"10\">&a;</svg>";

        Assert.Throws<FidsValidationException>(() => AirlineLogoInspector.Inspect(Encoding.UTF8.GetBytes(xml)));
    }

    [Fact]
    public void Plain_svg_with_references_inside_the_file_is_accepted()
    {
        var svg = Svg("""
            <defs><linearGradient id="g"><stop offset="0" stop-color="#fff"/></linearGradient></defs>
            <style>.a{fill:url(#g)}</style>
            <rect class="a" width="10" height="10" fill="url(#g)" style="stroke:url(#g)"/>
            <use href="#g"/>
            """);

        Assert.Equal(AirlineLogoInspector.Svg, AirlineLogoInspector.Inspect(svg).ContentType);
    }

    [Fact]
    public void The_type_comes_from_the_bytes_not_from_the_name()
    {
        // A PNG renamed .svg is still a PNG, and a script is not an image whatever it is called.
        Assert.Equal(AirlineLogoInspector.Png, AirlineLogoInspector.Inspect(Png(5, 5)).ContentType);
        Assert.Throws<FidsValidationException>(() => AirlineLogoInspector.Inspect(Encoding.UTF8.GetBytes("<script>alert(1)</script>")));
    }

    // ---- names ----

    [Theory]
    [InlineData("klm", "KLM")]
    [InlineData(" Tk ", "TK")]
    public void Airline_codes_are_stored_upper_case(string input, string expected) => Assert.Equal(expected, AirlineLogoRules.NormalizeCode(input));

    [Theory]
    [InlineData("")]
    [InlineData("a b")]
    [InlineData("../x")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUV")]
    public void Bad_airline_codes_are_refused(string input) => Assert.Null(AirlineLogoRules.NormalizeCode(input));

    [Theory]
    [InlineData("Arrival-Belt", "arrival-belt")]
    [InlineData("LG", "lg")]
    [InlineData("Custom_1", "custom_1")]
    public void Size_names_are_stored_lower_case(string input, string expected) => Assert.Equal(expected, AirlineLogoRules.NormalizeSize(input));

    [Theory]
    [InlineData("")]
    [InlineData("-x")]
    [InlineData("a/b")]
    [InlineData("a b")]
    public void Bad_size_names_are_refused(string input) => Assert.Null(AirlineLogoRules.NormalizeSize(input));

    // ---- unique key, replace, delete ----

    private static AirlineLogoService Service(InMemoryTenantFactory factory, string tenant = _tenantA) =>
        new(factory.Create(InMemoryTenantFactory.ConnectionStringOf(tenant)), TimeProvider.System);

    [Fact]
    public async Task Upload_stores_the_file_as_uploaded_with_its_size_and_checksum()
    {
        var factory = new InMemoryTenantFactory();
        var png = Png(300, 100);

        var result = await Service(factory).UploadAsync("klm", "Gate", null, png, "admin", TestContext.Current.CancellationToken);

        Assert.False(result.Replaced);
        Assert.Equal(("KLM", "gate", "image/png", 300, 100, "admin"), (result.Logo.AirlineCode, result.Logo.SizeName, result.Logo.ContentType, result.Logo.Width, result.Logo.Height, result.Logo.UploadedBy));
        await using var db = factory.Create(InMemoryTenantFactory.ConnectionStringOf(_tenantA));
        var stored = await db.AirlineLogoSet.SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(png, stored.ImageData);
        Assert.Equal(64, stored.Checksum.Length);
    }

    [Fact]
    public async Task Same_airline_and_size_in_another_letter_case_replaces_the_logo()
    {
        var factory = new InMemoryTenantFactory();
        var ct = TestContext.Current.CancellationToken;
        await Service(factory).UploadAsync("KLM", "gate", null, Png(10, 10), "first", ct);

        var again = await Service(factory).UploadAsync("klm", "GATE", null, Png(20, 20), "second", ct);

        Assert.True(again.Replaced);
        var all = await Service(factory).ListAsync(ct);
        var only = Assert.Single(all);
        Assert.Equal((20, "second"), (only.Width, only.UploadedBy));
    }

    [Fact]
    public async Task Different_sizes_and_airlines_are_separate_logos_listed_in_order()
    {
        var factory = new InMemoryTenantFactory();
        var ct = TestContext.Current.CancellationToken;
        var service = Service(factory);
        await service.UploadAsync("TK", "list", null, Png(10, 10), "a", ct);
        await service.UploadAsync("KLM", "gate", null, Png(10, 10), "a", ct);
        await service.UploadAsync("KLM", "my-custom", null, Png(10, 10), "a", ct);

        var list = await service.ListAsync(ct);

        Assert.Equal(["KLM/gate", "KLM/my-custom", "TK/list"], list.Select(l => $"{l.AirlineCode}/{l.SizeName}"));
    }

    [Fact]
    public async Task The_database_has_a_unique_key_on_code_and_size()
    {
        var factory = new InMemoryTenantFactory();
        await using var db = factory.Create(InMemoryTenantFactory.ConnectionStringOf(_tenantA));
        var model = ((DbContext)db).Model;
        var entity = model.FindEntityType(typeof(Aero.Fids.Domain.AirlineLogos.AirlineLogo))!;

        var index = Assert.Single(entity.GetIndexes());

        Assert.True(index.IsUnique);
        Assert.Equal(["AirlineCode", "SizeName", "Purpose"], index.Properties.Select(p => p.Name));
    }

    [Fact]
    public async Task Upload_refuses_a_bad_file_or_name_and_stores_nothing()
    {
        var factory = new InMemoryTenantFactory();
        var ct = TestContext.Current.CancellationToken;
        var service = Service(factory);

        await Assert.ThrowsAsync<FidsValidationException>(() => service.UploadAsync("KLM", "gate", null, Svg("<script/>"), "a", ct));
        await Assert.ThrowsAsync<FidsValidationException>(() => service.UploadAsync("KLM", "gate", null, Png(3000, 10), "a", ct));
        await Assert.ThrowsAsync<FidsValidationException>(() => service.UploadAsync("K L M", "gate", null, Png(10, 10), "a", ct));
        await Assert.ThrowsAsync<FidsValidationException>(() => service.UploadAsync("KLM", "no/slash", null, Png(10, 10), "a", ct));

        Assert.Empty(await service.ListAsync(ct));
    }

    [Fact]
    public async Task Delete_removes_one_size_only()
    {
        var factory = new InMemoryTenantFactory();
        var ct = TestContext.Current.CancellationToken;
        var service = Service(factory);
        await service.UploadAsync("KLM", "gate", null, Png(10, 10), "a", ct);
        await service.UploadAsync("KLM", "list", null, Png(10, 10), "a", ct);

        Assert.True(await service.DeleteAsync("klm", "GATE", null, ct));
        Assert.False(await service.DeleteAsync("KLM", "gate", null, ct));

        Assert.Equal("list", Assert.Single(await service.ListAsync(ct)).SizeName);
    }

    // ---- tenant isolation ----

    [Fact]
    public async Task A_logo_is_only_found_in_its_own_tenant()
    {
        var factory = new InMemoryTenantFactory();
        var ct = TestContext.Current.CancellationToken;
        await Service(factory, _tenantA).UploadAsync("KLM", "gate", null, Png(10, 10), "a", ct);
        var reader = new AirlineLogoReader(factory, new TwoTenantStore());

        Assert.NotNull(await reader.FindAsync(_tenantA, "KLM", "gate", null, ct));
        Assert.Null(await reader.FindAsync(_tenantB, "KLM", "gate", null, ct));
        Assert.Empty(await Service(factory, _tenantB).ListAsync(ct));
    }

    [Fact]
    public async Task The_reader_finds_a_logo_in_any_letter_case_and_ignores_unknown_tenants()
    {
        var factory = new InMemoryTenantFactory();
        var ct = TestContext.Current.CancellationToken;
        await Service(factory).UploadAsync("KLM", "arrival-belt", null, Png(40, 20), "a", ct);
        var reader = new AirlineLogoReader(factory, new TwoTenantStore());

        var found = await reader.FindAsync(_tenantA, "klm", "ARRIVAL-BELT", null, ct);

        Assert.Equal("image/png", found!.ContentType);
        Assert.Null(await reader.FindAsync("nope", "KLM", "arrival-belt", null, ct));
        Assert.Null(await reader.FindAsync(_tenantA, "KLM", "gate", null, ct));
    }

    // ---- serving: database, then disk, then 404 ----

    private sealed class Served(int status, byte[] body, IHeaderDictionary headers)
    {
        public int Status { get; } = status;
        public byte[] Body { get; } = body;
        public IHeaderDictionary Headers { get; } = headers;
    }

    private static async Task<Served> ServeAsync(
        InMemoryTenantFactory factory, string code, string size, string? diskRoot = null, string? query = null, string? referer = null,
        string? tenantClaim = null, string? ifNoneMatch = null, ITenantStore? store = null)
    {
        var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var ctx = new DefaultHttpContext { RequestServices = services };
        ctx.Response.Body = new MemoryStream();
        if (query is not null)
            ctx.Request.QueryString = new QueryString(query);
        if (referer is not null)
            ctx.Request.Headers.Referer = referer;
        if (ifNoneMatch is not null)
            ctx.Request.Headers.IfNoneMatch = ifNoneMatch;
        if (tenantClaim is not null)
            ctx.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(FidsClaimTypes.Tenant, tenantClaim)], "test"));

        var tenants = store ?? new TwoTenantStore();
        var result = await AirlineImageEndpoints.ServeAsync(
            code, size, ctx, new FidsImageOptions(diskRoot), new AirlineLogoReader(factory, tenants), tenants, TestContext.Current.CancellationToken);
        await result.ExecuteAsync(ctx);
        return new Served(ctx.Response.StatusCode, ((MemoryStream)ctx.Response.Body).ToArray(), ctx.Response.Headers);
    }

    private static string DiskWith(string code, string file, byte[] content)
    {
        var root = Path.Combine(Path.GetTempPath(), "aero-logo-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, code));
        File.WriteAllBytes(Path.Combine(root, code, file), content);
        return root;
    }

    [Fact]
    public async Task Exact_size_in_the_database_is_served_with_etag_and_cache_headers()
    {
        var factory = new InMemoryTenantFactory();
        var png = Png(30, 10);
        await Service(factory).UploadAsync("KLM", "gate", null, png, "a", TestContext.Current.CancellationToken);

        var served = await ServeAsync(factory, "klm", "Gate", query: "?tenant=LTBA");

        Assert.Equal(200, served.Status);
        Assert.Equal(png, served.Body);
        Assert.Equal("image/png", served.Headers.ContentType);
        Assert.StartsWith("public, max-age=", served.Headers.CacheControl.ToString());
        Assert.Equal("nosniff", served.Headers.XContentTypeOptions);
        Assert.False(string.IsNullOrEmpty(served.Headers.ETag));
    }

    [Fact]
    public async Task A_matching_etag_gets_304_and_a_replaced_logo_gets_a_new_etag()
    {
        var factory = new InMemoryTenantFactory();
        var ct = TestContext.Current.CancellationToken;
        await Service(factory).UploadAsync("KLM", "gate", null, Png(30, 10), "a", ct);
        var first = await ServeAsync(factory, "KLM", "gate", query: "?tenant=LTBA");

        var notModified = await ServeAsync(factory, "KLM", "gate", query: "?tenant=LTBA", ifNoneMatch: first.Headers.ETag.ToString());
        await Service(factory).UploadAsync("KLM", "gate", null, Png(31, 10), "a", ct);
        var replaced = await ServeAsync(factory, "KLM", "gate", query: "?tenant=LTBA", ifNoneMatch: first.Headers.ETag.ToString());

        Assert.Equal(304, notModified.Status);
        Assert.Empty(notModified.Body);
        Assert.Equal(200, replaced.Status);
        Assert.NotEqual(first.Headers.ETag.ToString(), replaced.Headers.ETag.ToString());
    }

    [Fact]
    public async Task The_database_wins_over_the_old_disk_folder()
    {
        var factory = new InMemoryTenantFactory();
        var fromDb = Png(30, 10);
        await Service(factory).UploadAsync("KLM", "lg", null, fromDb, "a", TestContext.Current.CancellationToken);
        var root = DiskWith("KLM", "lg.png", Png(99, 99));
        try
        {
            var served = await ServeAsync(factory, "KLM", "lg", root, "?tenant=LTBA");

            Assert.Equal(fromDb, served.Body);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Without_an_exact_size_in_the_database_the_old_disk_folder_is_used()
    {
        var factory = new InMemoryTenantFactory();
        await Service(factory).UploadAsync("KLM", "gate", null, Png(30, 10), "a", TestContext.Current.CancellationToken);
        var onDisk = Png(77, 77);
        var root = DiskWith("KLM", "lg.png", onDisk);
        try
        {
            // The database has KLM/gate only; lg is not converted from it.
            var served = await ServeAsync(factory, "klm", "LG", root, "?tenant=LTBA");

            Assert.Equal(200, served.Status);
            Assert.Equal(onDisk, served.Body);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Without_either_source_the_answer_is_404()
    {
        var factory = new InMemoryTenantFactory();
        var root = DiskWith("KLM", "lg.png", Png(1, 1));
        try
        {
            Assert.Equal(404, (await ServeAsync(factory, "TK", "lg", root, "?tenant=LTBA")).Status);
            Assert.Equal(404, (await ServeAsync(factory, "TK", "lg", null, "?tenant=LTBA")).Status);
            Assert.Equal(404, (await ServeAsync(factory, "../x", "lg", root, "?tenant=LTBA")).Status);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task A_logo_of_another_tenant_is_not_served()
    {
        var factory = new InMemoryTenantFactory();
        await Service(factory, _tenantA).UploadAsync("KLM", "gate", null, Png(30, 10), "a", TestContext.Current.CancellationToken);

        Assert.Equal(200, (await ServeAsync(factory, "KLM", "gate", query: "?tenant=LTBA")).Status);
        Assert.Equal(404, (await ServeAsync(factory, "KLM", "gate", query: "?tenant=ZZZZ")).Status);
        // The signed-in user's tenant decides before the query does, so an admin cannot read another tenant's logos by naming it.
        Assert.Equal(404, (await ServeAsync(factory, "KLM", "gate", query: "?tenant=LTBA", tenantClaim: "ZZZZ")).Status);
    }

    // ---- which tenant an image request is for ----

    private static async Task<string?> TenantOfAsync(string? query = null, string? referer = null, string? claim = null, ITenantStore? store = null)
    {
        var ctx = new DefaultHttpContext();
        if (query is not null)
            ctx.Request.QueryString = new QueryString(query);
        if (referer is not null)
            ctx.Request.Headers.Referer = referer;
        if (claim is not null)
            ctx.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(FidsClaimTypes.Tenant, claim)], "test"));
        return await AirlineImageEndpoints.ResolveTenantAsync(ctx, store ?? new TwoTenantStore(), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task The_tenant_comes_from_the_user_then_the_query_then_the_screen_page_that_asked()
    {
        Assert.Equal("ZZZZ", await TenantOfAsync(claim: "ZZZZ", query: "?tenant=LTBA"));
        Assert.Equal("LTBA", await TenantOfAsync(query: "?tenant=LTBA", referer: "https://fids.example/screen/?tenant=ZZZZ"));
        Assert.Equal("ZZZZ", await TenantOfAsync(referer: "https://fids.example/screen/?tenant=ZZZZ&name=gate-1"));
    }

    [Fact]
    public async Task With_two_tenants_and_no_hint_there_is_no_tenant_and_with_one_it_is_that_one()
    {
        Assert.Null(await TenantOfAsync());
        Assert.Null(await TenantOfAsync(referer: "https://fids.example/screen/"));
        Assert.Null(await TenantOfAsync(query: "?tenant=unknown"));
        Assert.Equal("LTBA", await TenantOfAsync(store: new TwoTenantStore(onlyFirst: true)));
    }

    // ---- a screen asks with ?tenant= (it is not signed in and sends no Referer), on a server with more than one airport ----

    [Fact]
    public async Task A_screen_request_with_the_tenant_finds_the_logo_of_that_airport_and_without_it_there_is_none()
    {
        var factory = new InMemoryTenantFactory();
        await Service(factory, _tenantA).UploadAsync("KL", "list", null, Png(30, 10), "a", TestContext.Current.CancellationToken);

        Assert.Equal(200, (await ServeAsync(factory, "KL", "list", query: "?tenant=LTBA")).Status);
        Assert.Equal(404, (await ServeAsync(factory, "KL", "list", query: "?tenant=ZZZZ")).Status);
        Assert.Equal(404, (await ServeAsync(factory, "KL", "list")).Status); // two airports, nothing to tell them apart
        Assert.Equal(404, (await ServeAsync(factory, "KL", "list", referer: "")).Status);
        Assert.Equal(200, (await ServeAsync(factory, "KL", "list", store: new TwoTenantStore(onlyFirst: true))).Status); // one airport: plain request works
    }

    [Fact]
    public async Task An_inactive_tenant_or_one_without_a_fids_database_is_refused_and_does_not_count_as_a_second_airport()
    {
        var active = Info("LTBA", active: true, fids: true);
        var inactive = Info("OLD1", active: false, fids: true);
        var noFids = Info("NOFD", active: true, fids: false);

        Assert.Null(await TenantOfAsync(query: "?tenant=OLD1", store: new ListTenantStore(active, inactive, noFids)));
        Assert.Null(await TenantOfAsync(query: "?tenant=NOFD", store: new ListTenantStore(active, inactive, noFids)));
        Assert.Equal("LTBA", await TenantOfAsync(query: "?tenant=LTBA", store: new ListTenantStore(active, inactive, noFids)));
        // Only one active tenant has a FIDS database, so a plain request is for it.
        Assert.Equal("LTBA", await TenantOfAsync(store: new ListTenantStore(active, inactive, noFids)));
        // Two do: no tenant without a hint.
        Assert.Null(await TenantOfAsync(store: new ListTenantStore(active, Info("ZZZZ", true, true), noFids)));
    }

    [Fact]
    public async Task The_signed_in_users_tenant_wins_over_the_query_with_two_airports()
    {
        Assert.Equal("ZZZZ", await TenantOfAsync(query: "?tenant=LTBA", claim: "ZZZZ"));
        Assert.Null(await TenantOfAsync(query: "?tenant=LTBA", claim: "NOPE"));
    }

    private static TenantInfo Info(string id, bool active, bool fids) => new(id, id, id, active,
        fids ? [new TenantInterfaceInfo(TenantInterfaceSettingConst.FidsInterfaceCodeKey,
            [new TenantInterfaceSettingInfo(TenantInterfaceSettingConst.FidsConnectionStringKey, InMemoryTenantFactory.ConnectionStringOf(id))])] : []);

    private sealed class ListTenantStore(params TenantInfo[] tenants) : ITenantStore
    {
        public Task<TenantInfo?> FindAsync(string tenantId, CancellationToken ct = default) =>
            Task.FromResult(tenants.FirstOrDefault(t => string.Equals(t.Id, tenantId, StringComparison.OrdinalIgnoreCase)));

        public Task<IReadOnlyList<TenantInfo>> GetActiveTenantsAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<TenantInfo>>([.. tenants.Where(t => t.IsActive)]);

        public void Invalidate() { }
    }

    // ---- fakes ----

    // One in-memory database per connection string, so every tenant has its own, like the real one-database-per-tenant setup.
    private sealed class InMemoryTenantFactory : IFidsDbContextFactory
    {
        private readonly string _run = Guid.NewGuid().ToString();

        public static string ConnectionStringOf(string tenant) => $"Host=db;Database=fids-{tenant}";

        public IFidsDbContext Create(string connectionString) =>
            new FidsDbContext(new DbContextOptionsBuilder<FidsDbContext>().UseInMemoryDatabase(_run + connectionString).Options);
    }

    private sealed class TwoTenantStore(bool onlyFirst = false) : ITenantStore
    {
        private static TenantInfo Tenant(string id) => new(id, id, id, true,
            [new TenantInterfaceInfo(TenantInterfaceSettingConst.FidsInterfaceCodeKey,
                [new TenantInterfaceSettingInfo(TenantInterfaceSettingConst.FidsConnectionStringKey, InMemoryTenantFactory.ConnectionStringOf(id))])]);

        private IReadOnlyList<TenantInfo> All => onlyFirst ? [Tenant(_tenantA)] : [Tenant(_tenantA), Tenant(_tenantB)];

        public Task<TenantInfo?> FindAsync(string tenantId, CancellationToken ct = default) =>
            Task.FromResult(All.FirstOrDefault(t => string.Equals(t.Id, tenantId, StringComparison.OrdinalIgnoreCase)));

        public Task<IReadOnlyList<TenantInfo>> GetActiveTenantsAsync(CancellationToken ct = default) => Task.FromResult(All);

        public void Invalidate() { }
    }
}
