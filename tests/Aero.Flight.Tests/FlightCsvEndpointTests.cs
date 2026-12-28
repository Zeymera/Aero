extern alias web;

using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using Aero.Flight.Api.Endpoints.Flights;
using Aero.Flight.Application;
using Aero.Flight.Application.Interfaces;
using Aero.Flight.Application.OpsFlights.Validators;
using Aero.Flight.Domain.Identity;
using Aero.Flight.Infrastructure.Persistence;
using Aero.Shared.Application.Persistence;
using Aero.Shared.Application.Services;
using Aero.Shared.Application.Tenancy;
using Aero.Shared.Contracts.Tenancy;
using Aero.Shared.Infrastructure.Authorization;
using FluentValidation;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Aero.Flight.Tests;

public class FlightCsvEndpointTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(WebApplication App, HttpClient Client)> StartAsync(string role, bool seed = false)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        var database = Guid.NewGuid().ToString();
        builder.Services.AddDbContext<AeroFlightDbContext>(o => o.UseInMemoryDatabase(database));
        builder.Services.AddScoped<IDataStoreContext>(sp => sp.GetRequiredService<AeroFlightDbContext>());
        builder.Services.AddScoped<IFlightDbContext>(sp => sp.GetRequiredService<AeroFlightDbContext>());
        builder.Services.AddMemoryCache();
        builder.Services.AddScoped<ITenantContext, TestTenant>();
        builder.Services.AddFlightApplication();
        builder.Services.AddValidatorsFromAssemblyContaining<ArrivalCreateRequestValidator>();
        builder.Services.AddSingleton<IUserPermissionService, RoleMap>();
        builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        builder.Services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();
        builder.Services.AddAuthorization();
        builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, HeaderAuthentication>("test", _ => { });
        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapFlightCsvEndpoints();

        if (seed)
        {
            await using var scope = app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AeroFlightDbContext>();
            await FlightServices.SeedAsync(db);
            var creation = FlightServices.Creation(db);
            var day = new DateTimeOffset(2026, 12, 30, 0, 0, 0, TimeSpan.Zero);
            await creation.CreateArrivalAsync(new("TK", "TK 100", day.AddHours(10), "LHR", AircraftCode: null, TerminalCode: null, Comment: "=cmd|' /C calc'!A0"), Ct);
            await creation.CreateDepartureAsync(new("TK", "TK 101", day.AddHours(9), "LHR"), Ct);
            await creation.CreateDepartureAsync(new("9Y", "9Y 7", day.AddDays(3).AddHours(9), "JFK"), Ct);
            var (_, cancelled) = await creation.CreateDepartureAsync(new("TK", "TK 102", day.AddHours(11), "LHR"), Ct);
            cancelled!.FlightUpdateStatus(Aero.Flight.Domain.Metadatas.FlightStatusCodes.Cancelled);
            await db.SaveChangesAsync(Ct);
        }

        await app.StartAsync(Ct);
        var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        client.DefaultRequestHeaders.Add("X-Test-Role", role);
        return (app, client);
    }

    private static MultipartFormDataContent File(string text)
    {
        return new MultipartFormDataContent { { new ByteArrayContent(Encoding.UTF8.GetBytes(text)), "file", "flights.csv" } };
    }

    [Fact]
    public async Task A_view_only_user_exports_and_reads_the_day_sheet_but_cannot_import_or_get_the_template()
    {
        var (app, viewer) = await StartAsync("Viewer");
        await using var _ = app;

        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync("/api/flights/export?fromDate=2026-12-30&toDate=2026-12-30", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync("/api/flights/day-sheet?date=2026-12-30", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync("/api/flights/import?dryRun=true", File("direction\nA"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync("/api/flights/import?dryRun=false", File("direction\nA"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync("/api/flights/import-template", Ct)).StatusCode);
    }

    [Fact]
    public async Task A_user_without_view_cannot_export()
    {
        var (app, nobody) = await StartAsync("Nobody");
        await using var _ = app;

        Assert.Equal(HttpStatusCode.Forbidden, (await nobody.GetAsync("/api/flights/export", Ct)).StatusCode);
    }

    [Fact]
    public async Task A_user_who_may_create_gets_through_to_the_file_checks()
    {
        var (app, creator) = await StartAsync("Creator");
        await using var _ = app;

        var noColumns = await creator.PostAsync("/api/flights/import?dryRun=true", File("foo,bar\n1,2\n"), Ct);
        var template = await creator.GetAsync("/api/flights/import-template", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, noColumns.StatusCode);
        Assert.Contains("CSV_MISSING_COLUMNS", await noColumns.Content.ReadAsStringAsync(Ct));
        Assert.Equal(HttpStatusCode.OK, template.StatusCode);
        Assert.Contains("direction,airline,flight_number,scheduled,other_airport", await template.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task The_export_filters_by_direction_and_dates_and_neutralises_formulas()
    {
        var (app, viewer) = await StartAsync("Viewer", seed: true);
        await using var _ = app;

        var all = await viewer.GetStringAsync("/api/flights/export?fromDate=2026-12-30&toDate=2026-12-30", Ct);
        var departures = await viewer.GetStringAsync("/api/flights/export?fromDate=2026-12-30&toDate=2026-12-30&direction=D", Ct);
        var wide = await viewer.GetStringAsync("/api/flights/export?fromDate=2026-12-30&toDate=2027-01-05&delimiter=%3B", Ct);
        var response = await viewer.GetAsync("/api/flights/export?fromDate=2026-12-30&toDate=2026-12-30", Ct);

        Assert.Equal("text/csv; charset=utf-8", response.Content.Headers.ContentType!.ToString());
        Assert.StartsWith("\uFEFFdirection,airline,flight_number", all);
        Assert.Contains("TK 100", all);
        Assert.Contains("TK 101", all);
        Assert.DoesNotContain("9Y 7", all);
        Assert.True(all.IndexOf("TK 101", StringComparison.Ordinal) < all.IndexOf("TK 100", StringComparison.Ordinal), "time order");
        Assert.Contains("TK 101", departures);
        Assert.DoesNotContain("TK 100", departures);
        Assert.Contains("9Y 7", wide);
        Assert.Contains("direction;airline;flight_number", wide);
    }

    [Fact]
    public async Task The_day_sheet_and_its_csv_hide_cancelled_flights_but_the_plain_export_keeps_them()
    {
        var (app, viewer) = await StartAsync("Viewer", seed: true);
        await using var _ = app;

        var sheet = await viewer.GetStringAsync("/api/flights/day-sheet?date=2026-12-30", Ct);
        var sheetCsv = await viewer.GetStringAsync("/api/flights/export?fromDate=2026-12-30&toDate=2026-12-30&excludeCancelled=true", Ct);
        var export = await viewer.GetStringAsync("/api/flights/export?fromDate=2026-12-30&toDate=2026-12-30", Ct);

        Assert.Contains("TK 101", sheet);
        Assert.DoesNotContain("TK 102", sheet);
        Assert.DoesNotContain("TK 102", sheetCsv);
        Assert.Contains("TK 102", export);
    }

    [Fact]
    public async Task The_export_file_name_carries_the_date_range_and_falls_back_with_one_bound()
    {
        var (app, viewer) = await StartAsync("Viewer", seed: true);
        await using var _ = app;
        var response = await viewer.GetAsync("/api/flights/export?fromDate=2026-12-28&toDate=2026-12-30", Ct);

        Assert.Equal("flights_2026-12-28_2026-12-30.csv", response.Content.Headers.ContentDisposition!.FileName);
        Assert.Equal("flights_2026-12-28_2026-12-30.csv", web::Aero.Flight.Web.Endpoints.Flights.FlightCsvDownloadEndpoints.ExportFileName("2026-12-28", "2026-12-30"));
        Assert.Equal("flights_from_2026-12-28.csv", web::Aero.Flight.Web.Endpoints.Flights.FlightCsvDownloadEndpoints.ExportFileName("2026-12-28", null));
        Assert.Equal("flights_until_2026-12-30.csv", web::Aero.Flight.Web.Endpoints.Flights.FlightCsvDownloadEndpoints.ExportFileName(null, "2026-12-30"));
        Assert.Equal("flights.csv", web::Aero.Flight.Web.Endpoints.Flights.FlightCsvDownloadEndpoints.ExportFileName(null, null));
    }

    private sealed class TestTenant : ITenantContext
    {
        public string TenantId => "test";
        public bool IsResolved => true;
        public string? GetSettingValue(string key) => null;
        public Task<string?> GetSettingValueAsync(string key, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public void Set(TenantInfo tenant) { }
    }

    private sealed class RoleMap : IUserPermissionService
    {
        public Task<IReadOnlySet<string>> GetPermissionsAsync(IReadOnlyCollection<string> roleNames, CancellationToken ct)
        {
            string[] codes = roleNames.Contains("Creator") ? [FlightPermissions.FlightView, FlightPermissions.FlightCreate]
                : roleNames.Contains("Viewer") ? [FlightPermissions.FlightView] : [];
            return Task.FromResult<IReadOnlySet<string>>(codes.ToHashSet());
        }
    }

    private sealed class HeaderAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identity = new ClaimsIdentity([new(ClaimTypes.Role, Request.Headers["X-Test-Role"].ToString())], Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }
}
