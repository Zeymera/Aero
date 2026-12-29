using System.Text.Json;
using Aero.Fids.Application.AirlineLogos;
using Aero.Fids.Application.Persistence;
using Aero.Fids.Domain;
using Aero.Fids.Domain.AirlineLogos;
using Aero.Fids.Domain.Flights;
using Aero.Fids.Domain.Settings;
using Aero.Fids.Infrastructure.Persistence;
using Aero.Fids.Web.Boards;
using Aero.Fids.Web.Endpoints.Images;
using Aero.Shared.Application.Tenancy;
using Aero.Shared.Contracts.Tenancy;
using Aero.Shared.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Aero.Fids.Tests;

// The purpose of an airline logo (business class counter logo or text): the key, the serving order, texts per language,
// the counter data set and the migration.
public class AirlineLogoPurposeTests
{
    private const string _tenantA = "LTBA";
    private const string _tenantB = "ZZZZ";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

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

    private sealed class Setup
    {
        public InMemoryTenantFactory Factory { get; } = new();
        public AirlineLogoDirectory Directory { get; }
        public ITenantStore Store { get; } = new TwoTenantStore();

        public Setup() => Directory = new AirlineLogoDirectory(Factory, Store, TimeProvider.System);

        public AirlineLogoService Service(string tenant = _tenantA) =>
            new(Factory.Create(InMemoryTenantFactory.ConnectionStringOf(tenant)), TimeProvider.System, Directory, new FixedTenant(tenant));

        public async Task AddLanguagesAsync(string tenant = _tenantA, params string[] codes)
        {
            await using var db = Factory.Create(InMemoryTenantFactory.ConnectionStringOf(tenant));
            foreach (var code in codes)
                db.ScreenLanguageSet.Add(ScreenLanguage.Create(code, code, false));
            await db.SaveChangesAsync(Ct);
        }

        public async Task<AirlineLogoContent?> ReadAsync(string code, string size, string? purpose, string tenant = _tenantA) =>
            await new AirlineLogoReader(Factory, Store).FindAsync(tenant, code, size, purpose, Ct);
    }

    // ---- names ----

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("  ", "")]
    [InlineData("business", "BUSINESS")]
    [InlineData(" First_1 ", "FIRST_1")]
    public void A_purpose_is_stored_upper_case_and_empty_means_the_normal_logo(string? input, string expected) =>
        Assert.Equal(expected, AirlineLogoRules.NormalizePurpose(input));

    [Theory]
    [InlineData("a b")]
    [InlineData("../x")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUV")]
    public void A_bad_purpose_is_refused(string input) => Assert.Null(AirlineLogoRules.NormalizePurpose(input));

    [Fact]
    public void A_text_has_one_to_one_hundred_characters_without_control_characters()
    {
        Assert.Equal("Business Class Check-in", AirlineLogoRules.NormalizeText("  Business Class Check-in "));
        Assert.Equal(100, AirlineLogoRules.NormalizeText(new string('x', 100))!.Length);
        Assert.Null(AirlineLogoRules.NormalizeText(new string('x', 101)));
        Assert.Null(AirlineLogoRules.NormalizeText("  "));
        Assert.Null(AirlineLogoRules.NormalizeText("two\nlines"));
    }

    // ---- the key: code + size + purpose ----

    [Fact]
    public async Task The_same_airline_and_size_can_have_one_entry_per_purpose()
    {
        var s = new Setup();
        var service = s.Service();
        await service.UploadAsync("KLM", "counter", null, Png(10, 10), "a", Ct);
        await service.UploadAsync("KLM", "counter", "business", Png(20, 20), "a", Ct);
        await service.UploadAsync("KLM", "counter", "FIRST", Png(30, 30), "a", Ct);

        var list = await service.ListAsync(Ct);

        Assert.Equal(["KLM/counter/", "KLM/counter/BUSINESS", "KLM/counter/FIRST"], list.Select(l => $"{l.AirlineCode}/{l.SizeName}/{l.Purpose}"));
        Assert.All(list, l => Assert.Equal("image", l.Kind));
    }

    [Fact]
    public async Task Replace_works_per_purpose_in_any_letter_case_and_leaves_the_others()
    {
        var s = new Setup();
        var service = s.Service();
        await service.UploadAsync("KLM", "counter", null, Png(10, 10), "first", Ct);
        await service.UploadAsync("KLM", "counter", "BUSINESS", Png(20, 20), "first", Ct);

        var again = await service.UploadAsync("klm", "COUNTER", "business", Png(40, 40), "second", Ct);

        Assert.True(again.Replaced);
        var list = await service.ListAsync(Ct);
        Assert.Equal(2, list.Count);
        Assert.Equal((10, "first"), (list[0].Width, list[0].UploadedBy));
        Assert.Equal((40, "second"), (list[1].Width, list[1].UploadedBy));
    }

    [Fact]
    public async Task Delete_removes_one_purpose_only()
    {
        var s = new Setup();
        var service = s.Service();
        await service.UploadAsync("KLM", "counter", null, Png(10, 10), "a", Ct);
        await service.UploadAsync("KLM", "counter", "BUSINESS", Png(10, 10), "a", Ct);

        Assert.True(await service.DeleteAsync("klm", "counter", "business", Ct));
        Assert.False(await service.DeleteAsync("KLM", "counter", "BUSINESS", Ct));

        Assert.Equal("", Assert.Single(await service.ListAsync(Ct)).Purpose);
    }

    [Fact]
    public async Task A_bad_purpose_stores_nothing()
    {
        var s = new Setup();

        await Assert.ThrowsAsync<FidsValidationException>(() => s.Service().UploadAsync("KLM", "counter", "no/slash", Png(10, 10), "a", Ct));
        await Assert.ThrowsAsync<FidsValidationException>(() => s.Service().SaveTextAsync("KLM", "counter", "a b", "Text", null, "a", Ct));

        Assert.Empty(await s.Service().ListAsync(Ct));
    }

    [Fact]
    public void The_database_key_is_code_size_and_purpose_and_unique()
    {
        var entity = new InMemoryTenantFactory().Create(InMemoryTenantFactory.ConnectionStringOf(_tenantA)) is DbContext db
            ? db.Model.FindEntityType(typeof(AirlineLogo))!
            : throw new InvalidOperationException();

        var index = Assert.Single(entity.GetIndexes());

        Assert.True(index.IsUnique);
        Assert.Equal(["AirlineCode", "SizeName", "Purpose"], index.Properties.Select(p => p.Name));
    }

    // ---- image or text ----

    [Fact]
    public async Task A_text_entry_keeps_the_image_columns_empty_and_has_a_kind()
    {
        var s = new Setup();
        await s.AddLanguagesAsync(_tenantA, "en", "tr");

        var saved = await s.Service().SaveTextAsync("KLM", "counter", "business", " Business Class Check-in ", new Dictionary<string, string> { ["tr"] = "Business Sınıfı Check-in" }, "admin", Ct);

        Assert.False(saved.Replaced);
        await using var db = s.Factory.Create(InMemoryTenantFactory.ConnectionStringOf(_tenantA));
        var row = await db.AirlineLogoSet.Include(l => l.Texts).SingleAsync(Ct);
        Assert.Equal((AirlineLogoKind.Text, "BUSINESS", "Business Class Check-in"), (row.Kind, row.Purpose, row.DefaultText));
        Assert.Equal(("", 0, 0, ""), (row.ContentType, row.Width, row.Height, row.Checksum));
        Assert.Empty(row.ImageData);
        Assert.Equal("Business Sınıfı Check-in", Assert.Single(row.Texts).Text);
        var listed = Assert.Single(await s.Service().ListAsync(Ct));
        Assert.Equal(("text", "Business Class Check-in"), (listed.Kind, listed.DefaultText));
        Assert.Equal("Business Sınıfı Check-in", listed.Texts!["tr"]);
    }

    [Fact]
    public async Task Text_limits_and_languages_are_checked()
    {
        var s = new Setup();
        await s.AddLanguagesAsync(_tenantA, "en", "tr");
        var service = s.Service();

        await Assert.ThrowsAsync<FidsValidationException>(() => service.SaveTextAsync("KLM", "counter", "", new string('x', 101), null, "a", Ct));
        await Assert.ThrowsAsync<FidsValidationException>(() => service.SaveTextAsync("KLM", "counter", "", " ", null, "a", Ct));
        await Assert.ThrowsAsync<FidsValidationException>(() => service.SaveTextAsync("KLM", "counter", "", "Ok", new Dictionary<string, string> { ["tr"] = new string('x', 101) }, "a", Ct));
        await Assert.ThrowsAsync<FidsValidationException>(() => service.SaveTextAsync("KLM", "counter", "", "Ok", new Dictionary<string, string> { ["xx"] = "Text" }, "a", Ct));
        // 100 characters is fine; a blank value for a language is left out.
        await service.SaveTextAsync("KLM", "counter", "", new string('x', 100), new Dictionary<string, string> { ["tr"] = "  ", ["EN"] = "English" }, "a", Ct);

        var only = Assert.Single(await service.ListAsync(Ct));
        Assert.Equal(["en"], only.Texts!.Keys);
    }

    [Fact]
    public async Task An_image_becomes_a_text_and_back_under_the_same_key_and_a_text_is_replaced_per_language()
    {
        var s = new Setup();
        await s.AddLanguagesAsync(_tenantA, "en", "tr", "nl");
        var service = s.Service();
        await service.UploadAsync("KLM", "counter", "BUSINESS", Png(10, 10), "a", Ct);

        var toText = await service.SaveTextAsync("KLM", "counter", "BUSINESS", "Business", new Dictionary<string, string> { ["tr"] = "İş", ["nl"] = "Zakelijk" }, "a", Ct);
        var edited = await service.SaveTextAsync("KLM", "counter", "BUSINESS", "Business 2", new Dictionary<string, string> { ["tr"] = "İş 2" }, "a", Ct);

        Assert.True(toText.Replaced);
        Assert.True(edited.Replaced);
        var entry = Assert.Single(await service.ListAsync(Ct));
        Assert.Equal(("text", "Business 2"), (entry.Kind, entry.DefaultText));
        Assert.Equal(new Dictionary<string, string> { ["tr"] = "İş 2" }, entry.Texts);
        Assert.Null(await s.ReadAsync("KLM", "counter", "BUSINESS"));

        await service.UploadAsync("KLM", "counter", "business", Png(12, 12), "a", Ct);
        var image = Assert.Single(await service.ListAsync(Ct));
        Assert.Equal(("image", 12, null), (image.Kind, image.Width, image.DefaultText));
        Assert.Null(image.Texts);
        await using var db = s.Factory.Create(InMemoryTenantFactory.ConnectionStringOf(_tenantA));
        Assert.Equal(0, await ((FidsDbContext)db).Set<AirlineLogoText>().CountAsync(Ct));
    }

    // ---- serving order: exact purpose, normal logo, old disk folder, 404 ----

    [Fact]
    public async Task The_reader_finds_the_purpose_first_then_the_normal_logo()
    {
        var s = new Setup();
        var normal = Png(10, 10);
        var business = Png(20, 20);
        await s.Service().UploadAsync("KLM", "counter", null, normal, "a", Ct);
        await s.Service().UploadAsync("KLM", "counter", "BUSINESS", business, "a", Ct);

        Assert.Equal(business, (await s.ReadAsync("klm", "COUNTER", "business"))!.Data);
        Assert.Equal(normal, (await s.ReadAsync("KLM", "counter", null))!.Data);
        Assert.Equal(normal, (await s.ReadAsync("KLM", "counter", ""))!.Data);
        // No entry for the purpose, an unusable purpose: the normal logo.
        Assert.Equal(normal, (await s.ReadAsync("KLM", "counter", "FIRST"))!.Data);
        Assert.Equal(normal, (await s.ReadAsync("KLM", "counter", "no/slash"))!.Data);
        // A purpose entry alone is never served for a request without one.
        await s.Service().UploadAsync("TK", "counter", "BUSINESS", business, "a", Ct);
        Assert.Null(await s.ReadAsync("TK", "counter", null));
        Assert.Null(await s.ReadAsync("TK", "counter", "FIRST"));
    }

    [Fact]
    public async Task A_text_entry_has_no_image_so_the_next_step_answers()
    {
        var s = new Setup();
        await s.AddLanguagesAsync(_tenantA, "en");
        var normal = Png(10, 10);
        await s.Service().UploadAsync("KLM", "counter", null, normal, "a", Ct);
        await s.Service().SaveTextAsync("KLM", "counter", "BUSINESS", "Business", null, "a", Ct);

        var found = await s.ReadAsync("KLM", "counter", "BUSINESS");

        Assert.Equal(normal, found!.Data);
        Assert.Equal("", found.Purpose);
    }

    private static async Task<(int Status, byte[] Body, IHeaderDictionary Headers)> ServeAsync(
        Setup s, string code, string size, string query, string? disk = null, string? ifNoneMatch = null)
    {
        var ctx = new DefaultHttpContext { RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider() };
        ctx.Response.Body = new MemoryStream();
        ctx.Request.QueryString = new QueryString(query);
        if (ifNoneMatch is not null)
            ctx.Request.Headers.IfNoneMatch = ifNoneMatch;
        var result = await AirlineImageEndpoints.ServeAsync(code, size, ctx, new FidsImageOptions(disk), new AirlineLogoReader(s.Factory, s.Store), s.Store, Ct);
        await result.ExecuteAsync(ctx);
        return (ctx.Response.StatusCode, ((MemoryStream)ctx.Response.Body).ToArray(), ctx.Response.Headers);
    }

    private static async Task<(int Status, JsonElement Body)> CatalogAsync(Setup s, string? code, string query)
    {
        var ctx = new DefaultHttpContext { RequestServices = new ServiceCollection().AddLogging().AddOptions().BuildServiceProvider() };
        ctx.Response.Body = new MemoryStream();
        ctx.Request.QueryString = new QueryString(query);
        var reader = new AirlineLogoReader(s.Factory, s.Store);
        var result = code is null
            ? await AirlineImageEndpoints.CatalogAsync(ctx, reader, s.Store, Ct)
            : await AirlineImageEndpoints.CatalogOfAsync(code, ctx, reader, s.Store, Ct);
        await result.ExecuteAsync(ctx);
        var bytes = ((MemoryStream)ctx.Response.Body).ToArray();
        return (ctx.Response.StatusCode, bytes.Length == 0 ? default : JsonDocument.Parse(bytes).RootElement.Clone());
    }

    [Fact]
    public async Task The_catalog_lists_the_entries_of_an_airline_with_size_purpose_kind_texts_and_url()
    {
        var s = new Setup();
        await s.AddLanguagesAsync(_tenantA, "en", "tr");
        await s.Service().UploadAsync("KLM", "counter", null, Png(20, 6), "a", Ct);
        await s.Service().UploadAsync("KLM", "counter", "BUSINESS", Png(30, 9), "a", Ct);
        await s.Service().SaveTextAsync("KLM", "counter", "FIRST", "First", new Dictionary<string, string> { ["tr"] = "Birinci" }, "a", Ct);
        await s.Service().UploadAsync("TK", "list", null, Png(10, 10), "a", Ct);

        var (status, body) = await CatalogAsync(s, "klm", "?tenant=LTBA");

        Assert.Equal(200, status);
        var logos = body.GetProperty("logos").EnumerateArray().ToList();
        Assert.Equal(3, logos.Count);
        Assert.All(logos, l => Assert.Equal("KLM", l.GetProperty("airlineCode").GetString()));
        // Ordered by size, then purpose: the normal one first.
        Assert.Equal(["", "BUSINESS", "FIRST"], logos.Select(l => l.GetProperty("purpose").GetString()));
        Assert.Equal("image", logos[0].GetProperty("kind").GetString());
        Assert.Equal(20, logos[0].GetProperty("width").GetInt32());
        Assert.Equal(6, logos[0].GetProperty("height").GetInt32());
        Assert.StartsWith("/images/airlines/KLM/counter?v=", logos[0].GetProperty("url").GetString());
        Assert.StartsWith("/images/airlines/KLM/counter?purpose=BUSINESS&v=", logos[1].GetProperty("url").GetString());
        Assert.False(logos[0].TryGetProperty("texts", out _));
        Assert.Equal("text", logos[2].GetProperty("kind").GetString());
        Assert.False(logos[2].TryGetProperty("url", out _));
        Assert.Equal("First", logos[2].GetProperty("defaultText").GetString());
        Assert.Equal("Birinci", logos[2].GetProperty("texts").GetProperty("tr").GetString());
    }

    [Fact]
    public async Task The_catalog_url_serves_the_entry_it_names()
    {
        var s = new Setup();
        var business = Png(30, 9);
        await s.Service().UploadAsync("KLM", "counter", null, Png(20, 6), "a", Ct);
        await s.Service().UploadAsync("KLM", "counter", "BUSINESS", business, "a", Ct);

        var (_, body) = await CatalogAsync(s, "KLM", "?tenant=LTBA");
        var url = body.GetProperty("logos")[1].GetProperty("url").GetString()!;
        var query = url[(url.IndexOf('?') + 1)..];

        Assert.Equal(business, (await ServeAsync(s, "KLM", "counter", "?tenant=LTBA&" + query)).Body);
    }

    [Fact]
    public async Task The_catalog_of_an_airline_without_entries_is_an_empty_list()
    {
        var s = new Setup();
        await s.Service().UploadAsync("KLM", "counter", null, Png(20, 6), "a", Ct);

        var (status, body) = await CatalogAsync(s, "TK", "?tenant=LTBA");

        Assert.Equal(200, status);
        Assert.Equal(0, body.GetProperty("logos").GetArrayLength());
    }

    [Fact]
    public async Task The_catalog_takes_codes_in_any_case_lists_several_or_all_and_stays_with_the_tenant()
    {
        var s = new Setup();
        await s.Service().UploadAsync("KLM", "list", null, Png(20, 6), "a", Ct);
        await s.Service().UploadAsync("TK", "list", null, Png(20, 6), "a", Ct);
        await s.Service().UploadAsync("DL", "list", null, Png(20, 6), "a", Ct);
        await using (var other = s.Factory.Create(InMemoryTenantFactory.ConnectionStringOf(_tenantB)))
            await new AirlineLogoService(other, TimeProvider.System).UploadAsync("PC", "list", null, Png(5, 5), "a", Ct);

        static IEnumerable<string?> Codes(JsonElement body) => body.GetProperty("logos").EnumerateArray().Select(l => l.GetProperty("airlineCode").GetString());

        Assert.Equal(["KLM", "TK"], Codes((await CatalogAsync(s, null, "?tenant=LTBA&codes=tk,klm")).Body));
        Assert.Equal(["DL", "KLM", "TK"], Codes((await CatalogAsync(s, null, "?tenant=LTBA")).Body));
        Assert.Equal(["PC"], Codes((await CatalogAsync(s, null, "?tenant=ZZZZ")).Body));
        Assert.Equal(["KLM"], Codes((await CatalogAsync(s, "Klm", "?tenant=LTBA")).Body));
    }

    [Fact]
    public async Task The_catalog_refuses_a_bad_code_or_an_unknown_tenant()
    {
        var s = new Setup();
        await s.Service().UploadAsync("KLM", "list", null, Png(20, 6), "a", Ct);

        Assert.Equal(404, (await CatalogAsync(s, "a b", "?tenant=LTBA")).Status);
        Assert.Equal(400, (await CatalogAsync(s, null, "?tenant=LTBA&codes=KLM,../x")).Status);
        Assert.Equal(404, (await CatalogAsync(s, "KLM", "?tenant=NOPE")).Status);
    }

    [Fact]
    public async Task The_endpoint_serves_by_purpose_with_an_etag_per_resolved_row_and_falls_back_to_the_normal_logo()
    {
        var s = new Setup();
        var same = Png(10, 10);
        await s.Service().UploadAsync("KLM", "counter", null, same, "a", Ct);
        await s.Service().UploadAsync("KLM", "counter", "BUSINESS", same, "a", Ct);
        await s.Service().UploadAsync("KLM", "counter", "FIRST", Png(30, 30), "a", Ct);

        var normal = await ServeAsync(s, "KLM", "counter", "?tenant=LTBA");
        var business = await ServeAsync(s, "KLM", "counter", "?tenant=LTBA&purpose=business");
        var first = await ServeAsync(s, "klm", "Counter", "?purpose=FIRST&tenant=LTBA");
        var unknown = await ServeAsync(s, "KLM", "counter", "?tenant=LTBA&purpose=PRIORITY");

        Assert.All([normal, business, first, unknown], r => Assert.Equal(200, r.Status));
        Assert.Equal(Png(30, 30), first.Body);
        Assert.Equal(same, business.Body);
        // Same bytes, but every resolved row has its own ETag; a purpose without an entry answers with the normal logo, so with its ETag.
        Assert.NotEqual(normal.Headers.ETag.ToString(), business.Headers.ETag.ToString());
        Assert.Equal(normal.Headers.ETag.ToString(), unknown.Headers.ETag.ToString());
        Assert.StartsWith("public, max-age=", business.Headers.CacheControl.ToString());

        var notModified = await ServeAsync(s, "KLM", "counter", "?tenant=LTBA&purpose=BUSINESS", ifNoneMatch: business.Headers.ETag.ToString());
        Assert.Equal(304, notModified.Status);
    }

    [Fact]
    public async Task Without_an_entry_for_the_purpose_or_the_normal_one_the_old_disk_folder_answers_then_404()
    {
        var s = new Setup();
        await s.Service().UploadAsync("TK", "counter", "BUSINESS", Png(10, 10), "a", Ct);
        var root = Path.Combine(Path.GetTempPath(), "aero-logo-purpose-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "KLM"));
        var onDisk = Png(77, 77);
        await File.WriteAllBytesAsync(Path.Combine(root, "KLM", "counter.png"), onDisk, Ct);
        try
        {
            Assert.Equal(onDisk, (await ServeAsync(s, "KLM", "counter", "?tenant=LTBA&purpose=BUSINESS", root)).Body);
            // TK has only the BUSINESS entry: asked without it, the disk folder has nothing either.
            Assert.Equal(404, (await ServeAsync(s, "TK", "counter", "?tenant=LTBA", root)).Status);
            Assert.Equal(200, (await ServeAsync(s, "TK", "counter", "?tenant=LTBA&purpose=BUSINESS", root)).Status);
        }
        finally { Directory.Delete(root, true); }
    }

    // ---- the counter data set ----

    private static FidsFlight Departure(string? checkinClass, string airline = "ZA") =>
        Flights.Make(1, FlightTypes.Departure, resources: [new FidsResource(ResourceKinds.Counter, "11", null, null, CheckinClassCode: checkinClass)])
        with
        { Designators = [new FidsFlightDesignator(airline, "1")] };

    private static CounterDataSetItem ItemOf(FidsFlight flight, AirlineLogoSnapshot? logos) =>
        (CounterDataSetItem)ResourceDatasetProjector.ProjectOne(flight, ResourceKinds.Counter, "11", (_, _) => true, logos)!;

    [Fact]
    public async Task A_counter_item_carries_the_logo_purpose_and_the_texts_of_its_class()
    {
        var s = new Setup();
        await s.AddLanguagesAsync(_tenantA, "en", "tr");
        await s.Service().SaveTextAsync("ZA", "counter", "BUSINESS", "Business Class Check-in", new Dictionary<string, string> { ["tr"] = "Business Sınıfı Check-in" }, "a", Ct);
        await s.Service().UploadAsync("ZA", "counter", "FIRST", Png(10, 10), "a", Ct);
        var logos = await s.Directory.GetAsync(_tenantA, Ct);

        var business = ItemOf(Departure("business"), logos);
        var first = ItemOf(Departure("FIRST"), logos);

        Assert.Equal("BUSINESS", business.LogoPurpose);
        Assert.Equal("Business Class Check-in", business.LogoText);
        Assert.Equal("Business Sınıfı Check-in", business.LogoTexts!["tr"]);
        // An image entry for the class: the purpose, no text.
        Assert.Equal(("FIRST", null, null), (first.LogoPurpose, first.LogoText, first.LogoTexts));
    }

    [Fact]
    public async Task A_counter_without_an_entry_for_its_class_gets_the_normal_text_or_nothing()
    {
        var s = new Setup();
        await s.AddLanguagesAsync(_tenantA, "en");
        await s.Service().SaveTextAsync("ZA", "counter", "", "Check-in", null, "a", Ct);
        await s.Service().UploadAsync("ZA", "counter", "FIRST", Png(10, 10), "a", Ct);
        // Entries of other sizes and airlines are not for this counter.
        await s.Service().SaveTextAsync("ZA", "gate", "BUSINESS", "Gate text", null, "a", Ct);
        await s.Service().SaveTextAsync("KL", "counter", "NORMAL", "Other airline", null, "a", Ct);
        var logos = await s.Directory.GetAsync(_tenantA, Ct);

        var normal = ItemOf(Departure("NORMAL"), logos);
        var noClass = ItemOf(Departure(null), logos);
        var other = ItemOf(Departure("BUSINESS", "XX"), logos);

        Assert.Equal((null, "Check-in"), (normal.LogoPurpose, normal.LogoText));
        Assert.Equal((null, "Check-in"), (noClass.LogoPurpose, noClass.LogoText));
        Assert.Equal((null, null, null), (other.LogoPurpose, other.LogoText, other.LogoTexts));
    }

    // ---- the gate data set: the gate code is the purpose ----

    private static FidsFlight GateFlight(string gate, string airline = "ZA") =>
        Flights.Make(1, FlightTypes.Departure, resources: [new FidsResource(ResourceKinds.Gate, gate, null, null)])
        with
        { Designators = [new FidsFlightDesignator(airline, "1")] };

    private static GateDataSetItem GateItem(FidsFlight flight, AirlineLogoSnapshot? logos) =>
        (GateDataSetItem)ResourceDatasetProjector.ProjectOne(flight, ResourceKinds.Gate, flight.Resources[0].Code, (_, _) => true, logos)!;

    [Fact]
    public async Task A_gate_looks_up_its_own_code_first_then_the_normal_gate_entry_then_nothing()
    {
        var s = new Setup();
        await s.AddLanguagesAsync(_tenantA, "en", "tr");
        await s.Service().SaveTextAsync("ZA", "gate", "d5", "Pier D", new Dictionary<string, string> { ["tr"] = "D İskelesi" }, "a", Ct);
        await s.Service().UploadAsync("ZA", "gate", "D6", Png(10, 10), "a", Ct);
        await s.Service().SaveTextAsync("ZA", "gate", "", "Gate", null, "a", Ct);
        await s.Service().SaveTextAsync("KL", "gate", "D7", "Other airline", null, "a", Ct);
        // A counter entry with the same purpose is not for a gate.
        await s.Service().SaveTextAsync("ZA", "counter", "D8", "Counter only", null, "a", Ct);
        var logos = await s.Directory.GetAsync(_tenantA, Ct);

        var d5 = GateItem(GateFlight("D5"), logos);
        var d6 = GateItem(GateFlight("D6"), logos);
        var d7 = GateItem(GateFlight("D7"), logos);
        var d8 = GateItem(GateFlight("D8"), logos);

        Assert.Equal(("D5", "Pier D", "D İskelesi"), (d5.LogoPurpose, d5.LogoText, d5.LogoTexts!["tr"]));
        Assert.Equal(("D6", null, null), (d6.LogoPurpose, d6.LogoText, d6.LogoTexts));
        // No entry for the gate: the normal gate text, without a purpose.
        Assert.Equal((null, "Gate"), (d7.LogoPurpose, d7.LogoText));
        Assert.Empty(d7.LogoTexts!);
        Assert.Equal((null, "Gate"), (d8.LogoPurpose, d8.LogoText));
    }

    [Fact]
    public async Task A_gate_without_any_entry_or_without_a_lookup_keeps_the_old_json()
    {
        var s = new Setup();
        await s.Service().UploadAsync("ZA", "gate", null, Png(10, 10), "a", Ct);
        var logos = await s.Directory.GetAsync(_tenantA, Ct);
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

        // The normal image of the gate size is not part of the data set: the design asks for lg as before.
        foreach (var item in new[] { GateItem(GateFlight("D5"), logos), GateItem(GateFlight("D5"), null) })
        {
            var json = JsonSerializer.SerializeToElement(item, web);
            Assert.False(json.TryGetProperty("logoPurpose", out _));
            Assert.False(json.TryGetProperty("logoText", out _));
            Assert.False(json.TryGetProperty("logoTexts", out _));
            Assert.Equal("D5", json.GetProperty("gateCode").GetString());
        }

        // Belts are not wired: they never carry the fields.
        var belt = Flights.Make(2, FlightTypes.Arrival, resources: [new FidsResource(ResourceKinds.Belt, "B1", null, null)]);
        Assert.IsType<BeltDataSetItem>(ResourceDatasetProjector.ProjectOne(belt, ResourceKinds.Belt, "B1", (_, _) => true, logos));
    }

    [Fact]
    public async Task Nothing_set_means_the_old_json_and_the_new_fields_are_additive()
    {
        var s = new Setup();
        var item = ItemOf(Departure("BUSINESS"), await s.Directory.GetAsync(_tenantA, Ct));
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

        var json = JsonSerializer.SerializeToElement(item, web);

        Assert.False(json.TryGetProperty("logoPurpose", out _));
        Assert.False(json.TryGetProperty("logoText", out _));
        Assert.False(json.TryGetProperty("logoTexts", out _));
        Assert.Equal("BUSINESS", json.GetProperty("checkinClassCode").GetString());

        await s.AddLanguagesAsync(_tenantA, "en");
        await s.Service().SaveTextAsync("ZA", "counter", "BUSINESS", "Business", null, "a", Ct);
        var withText = JsonSerializer.SerializeToElement(ItemOf(Departure("BUSINESS"), await s.Directory.GetAsync(_tenantA, Ct)), web);
        Assert.Equal("BUSINESS", withText.GetProperty("logoPurpose").GetString());
        Assert.Equal("Business", withText.GetProperty("logoText").GetString());
    }

    [Fact]
    public async Task The_directory_follows_changes_made_through_the_service_and_keeps_tenants_apart()
    {
        var s = new Setup();
        await s.AddLanguagesAsync(_tenantA, "en");
        Assert.Null((await s.Directory.GetAsync(_tenantA, Ct)).Find("ZA", "counter", "BUSINESS"));

        await s.Service().SaveTextAsync("ZA", "counter", "BUSINESS", "Business", null, "a", Ct);

        Assert.Equal("Business", (await s.Directory.GetAsync(_tenantA, Ct)).Find("za", "COUNTER", "business")!.Text);
        Assert.Null((await s.Directory.GetAsync(_tenantB, Ct)).Find("ZA", "counter", "BUSINESS"));
        Assert.Null(await s.ReadAsync("ZA", "counter", "BUSINESS", _tenantB));
        Assert.Empty(await s.Service(_tenantB).ListAsync(Ct));

        await s.Service().DeleteAsync("ZA", "counter", "BUSINESS", Ct);
        Assert.Null((await s.Directory.GetAsync(_tenantA, Ct)).Find("ZA", "counter", "BUSINESS"));
    }

    [Fact]
    public async Task A_logo_of_another_tenant_is_not_served_for_a_purpose()
    {
        var s = new Setup();
        await s.Service(_tenantA).UploadAsync("KLM", "counter", "BUSINESS", Png(10, 10), "a", Ct);

        Assert.Equal(200, (await ServeAsync(s, "KLM", "counter", "?tenant=LTBA&purpose=BUSINESS")).Status);
        Assert.Equal(404, (await ServeAsync(s, "KLM", "counter", "?tenant=ZZZZ&purpose=BUSINESS")).Status);
    }

    // ---- the migration (own PostgreSQL container) ----

    [Fact]
    [Trait("Kind", "Postgres")]
    public async Task The_migration_keeps_existing_logos_as_images_with_the_empty_purpose()
    {
        PostgreSqlContainer container;
        try
        {
            Environment.SetEnvironmentVariable("TESTCONTAINERS_RYUK_DISABLED", "true");
            container = new PostgreSqlBuilder("postgres:17-alpine").Build();
            await container.StartAsync(Ct);
        }
        catch (Exception ex)
        {
            Assert.Skip("PostgreSQL container could not be started (is Docker running?): " + ex.Message);
            return;
        }

        await using var _ = container;
        await using var db = new FidsDbContext(new DbContextOptionsBuilder<FidsDbContext>()
            .UseNpgsql(container.GetConnectionString(), npgsql => npgsql.MigrationsAssembly("Aero.Fids.Migrations")).Options);
        var migrator = db.GetService<IMigrator>();

        await migrator.MigrateAsync("20261229111414_DisplayClientGroups", Ct);
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO \"AirlineLogo\" (\"AirlineCode\", \"SizeName\", \"ContentType\", \"ImageData\", \"Width\", \"Height\", \"Checksum\", \"UploadedAt\", \"UploadedBy\") VALUES " +
            "('KLM', 'gate', 'image/png', '\\x89504e47'::bytea, 10, 10, 'abc', now(), 'admin');", Ct);

        await migrator.MigrateAsync(null, Ct);

        var row = await db.AirlineLogoSet.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(("KLM", "gate", "", AirlineLogoKind.Image, 4), (row.AirlineCode, row.SizeName, row.Purpose, row.Kind, row.ImageData.Length));
        // The same airline and size can now have a purpose, and the empty purpose stays unique.
        db.AirlineLogoSet.Add(AirlineLogo.CreateImage("KLM", "gate", "BUSINESS", "image/png", [1], 1, 1, "x", DateTimeOffset.UtcNow, "a"));
        await db.SaveChangesAsync(Ct);
        db.AirlineLogoSet.Add(AirlineLogo.CreateImage("KLM", "gate", "", "image/png", [1], 1, 1, "x", DateTimeOffset.UtcNow, "a"));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
    }

    // ---- fakes ----

    private sealed class FixedTenant(string id) : ITenantContext
    {
        public string TenantId => id;
        public bool IsResolved => true;
        public string? GetSettingValue(string key) => null;
        public Task<string?> GetSettingValueAsync(string key, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public void Set(TenantInfo tenant) { }
    }

    private sealed class InMemoryTenantFactory : IFidsDbContextFactory
    {
        private readonly string _run = Guid.NewGuid().ToString();

        public static string ConnectionStringOf(string tenant) => $"Host=db;Database=fids-{tenant}";

        public IFidsDbContext Create(string connectionString) =>
            new FidsDbContext(new DbContextOptionsBuilder<FidsDbContext>().UseInMemoryDatabase(_run + connectionString).Options);
    }

    private sealed class TwoTenantStore : ITenantStore
    {
        private static TenantInfo Tenant(string id) => new(id, id, id, true,
            [new TenantInterfaceInfo(TenantInterfaceSettingConst.FidsInterfaceCodeKey,
                [new TenantInterfaceSettingInfo(TenantInterfaceSettingConst.FidsConnectionStringKey, InMemoryTenantFactory.ConnectionStringOf(id))])]);

        private static readonly IReadOnlyList<TenantInfo> _all = [Tenant(_tenantA), Tenant(_tenantB)];

        public Task<TenantInfo?> FindAsync(string tenantId, CancellationToken ct = default) =>
            Task.FromResult(_all.FirstOrDefault(t => string.Equals(t.Id, tenantId, StringComparison.OrdinalIgnoreCase)));

        public Task<IReadOnlyList<TenantInfo>> GetActiveTenantsAsync(CancellationToken ct = default) => Task.FromResult(_all);

        public void Invalidate() { }
    }
}
