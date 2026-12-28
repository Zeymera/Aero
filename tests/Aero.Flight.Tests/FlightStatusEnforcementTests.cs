using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Aero.Flight.Api.Endpoints.Flights;
using Aero.Flight.Api.Infrastructure;
using Aero.Flight.Api.Infrastructure.Middleware;
using Aero.Flight.Application;
using Aero.Flight.Application.Interfaces;
using Aero.Flight.Application.OpsFlights;
using Aero.Flight.Application.OpsFlights.Commands;
using Aero.Flight.Application.OpsFlights.Validators;
using Aero.Flight.Contracts.Inbound;
using Aero.Flight.Contracts.Requests.Flights;
using Aero.Flight.Domain.Identity;
using Aero.Flight.Domain.Metadatas;
using Aero.Flight.Domain.Ops;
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
using static Aero.Flight.Tests.FlightServices;

namespace Aero.Flight.Tests;

public class FlightStatusEnforcementTests
{
    private static readonly DateTimeOffset _noon = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Rights(StatusRights rights) : IStatusRightsProvider
    {
        public Task<StatusRights> GetAsync(CancellationToken ct) => Task.FromResult(rights);
    }

    private sealed class ListLogger : ILogger<FlightUpdateService>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    private static readonly StatusRights _biller = new(true, false);
    private static readonly StatusRights _billingSystem = new(true, true);

    private static FlightUpdateService Service(AeroFlightDbContext context, StatusRights rights = default, ILogger<FlightUpdateService>? logger = null) => new(
        context, Rules, new FlightCountryTypeResolver(context), new FlightAutoLinker(context), AutoClose, logger: logger, rightsProvider: new Rights(rights));

    private static UpdateFlightStatusCommandHandler<TFlight> Status<TFlight>(AeroFlightDbContext context, StatusRights rights = default)
        where TFlight : OpsFlight => new(context, Rules, AutoClose, new Rights(rights));

    private static async Task<(AeroFlightDbContext Context, ArrivalFlight Arrival, DepartureFlight Departure)> FlightsAsync(string name)
    {
        var context = await ContextAsync(name);
        var (_, arrival) = await Creation(context).CreateArrivalAsync(new ArrivalFlightCreationInput("TK", "100", _noon, "LHR"), Ct);
        var (_, departure) = await Creation(context).CreateDepartureAsync(new DepartureFlightCreationInput("TK", "101", _noon.AddHours(2), "LHR"), Ct);
        return (context, arrival!, departure!);
    }

    // Straight to a status the way a seeder does, with no policy.
    private static async Task SeedStatusAsync(AeroFlightDbContext context, OpsFlight flight, string status)
    {
        flight.FlightUpdateStatus(status);
        await context.SaveChangesAsync(Ct);
    }

    private static async Task<string> StoredAsync<TFlight>(AeroFlightDbContext context) where TFlight : OpsFlight =>
        (await context.Set<TFlight>().AsNoTracking().SingleAsync(Ct)).Status;

    [Fact]
    public async Task A_forbidden_status_change_is_refused_with_the_allowed_next_statuses()
    {
        var (context, arrival, _) = await FlightsAsync(nameof(A_forbidden_status_change_is_refused_with_the_allowed_next_statuses));
        await using var _c = context;
        await SeedStatusAsync(context, arrival, "AIR");

        var error = await Assert.ThrowsAsync<FlightStatusChangeException>(() =>
            Status<ArrivalFlight>(context).HandleAsync(new UpdateFlightStatusCommand<ArrivalFlight>(arrival.Id, "CNL"), Ct));

        Assert.Contains("AIR cannot change to CNL for an arrival", error.Message);
        Assert.Contains("Allowed next statuses: EST, LND, ONB, DIV.", error.Message);
    }

    [Fact]
    public async Task A_replace_with_a_forbidden_status_is_refused_too()
    {
        var (context, _, departure) = await FlightsAsync(nameof(A_replace_with_a_forbidden_status_is_refused_too));
        await using var _c = context;
        await SeedStatusAsync(context, departure, "AIR");

        await Assert.ThrowsAsync<FlightStatusChangeException>(() => Service(context).ReplaceDepartureAsync(
            departure.Id, new UpdateDepartureFlightRequest(_noon.AddHours(2), "LHR", "J", "101", "DIV"), Ct));
    }

    [Fact]
    public async Task An_allowed_status_change_is_applied()
    {
        var (context, arrival, departure) = await FlightsAsync(nameof(An_allowed_status_change_is_applied));
        await using var _c = context;

        Assert.True(await Status<ArrivalFlight>(context).HandleAsync(new UpdateFlightStatusCommand<ArrivalFlight>(arrival.Id, "LND"), Ct));
        Assert.True(await Status<DepartureFlight>(context).HandleAsync(new UpdateFlightStatusCommand<DepartureFlight>(departure.Id, "CNL"), Ct));

        Assert.Equal("LND", await StoredAsync<ArrivalFlight>(context));
        var stored = await context.Set<DepartureFlight>().AsNoTracking().SingleAsync(Ct);
        Assert.Equal((FlightStatusCodes.Cancelled, true), (stored.Status, stored.CancellationDateTime is not null));
    }

    [Fact]
    public async Task Invoicing_needs_the_billing_permission()
    {
        var (context, arrival, _) = await FlightsAsync(nameof(Invoicing_needs_the_billing_permission));
        await using var _c = context;
        await SeedStatusAsync(context, arrival, "COM");

        await Assert.ThrowsAsync<FlightStatusChangeException>(() =>
            Status<ArrivalFlight>(context).HandleAsync(new UpdateFlightStatusCommand<ArrivalFlight>(arrival.Id, "INV"), Ct));
        Assert.Equal("COM", await StoredAsync<ArrivalFlight>(context));

        Assert.True(await Status<ArrivalFlight>(context, _biller).HandleAsync(new UpdateFlightStatusCommand<ArrivalFlight>(arrival.Id, "INV"), Ct));
        Assert.Equal("INV", await StoredAsync<ArrivalFlight>(context));
    }

    [Fact]
    public async Task The_billing_system_sets_an_invoiced_flight_back_to_completed_and_changes_nothing_else()
    {
        var (context, arrival, _) = await FlightsAsync(nameof(The_billing_system_sets_an_invoiced_flight_back_to_completed_and_changes_nothing_else));
        await using var _c = context;
        arrival.UpdateComment("before");
        await SeedStatusAsync(context, arrival, "INV");

        Assert.True(await Status<ArrivalFlight>(context, _billingSystem).HandleAsync(new UpdateFlightStatusCommand<ArrivalFlight>(arrival.Id, "COM"), Ct));

        var stored = await context.Set<ArrivalFlight>().AsNoTracking().SingleAsync(Ct);
        Assert.Equal(("COM", "before", _noon), (stored.Status, stored.Comment, stored.Sta));
    }

    [Fact]
    public async Task After_the_reverse_the_flight_can_be_edited_until_it_is_invoiced_again()
    {
        var (context, arrival, _) = await FlightsAsync(nameof(After_the_reverse_the_flight_can_be_edited_until_it_is_invoiced_again));
        await using var _c = context;
        await SeedStatusAsync(context, arrival, "INV");
        await Status<ArrivalFlight>(context, _billingSystem).HandleAsync(new UpdateFlightStatusCommand<ArrivalFlight>(arrival.Id, "COM"), Ct);

        arrival.UpdateComment("corrected");
        await context.SaveChangesAsync(Ct);
        Assert.Equal("corrected", (await context.Set<ArrivalFlight>().AsNoTracking().SingleAsync(Ct)).Comment);

        await Status<ArrivalFlight>(context, _biller).HandleAsync(new UpdateFlightStatusCommand<ArrivalFlight>(arrival.Id, "INV"), Ct);
        arrival.UpdateComment("too late");
        await Assert.ThrowsAsync<BilledFlightException>(() => context.SaveChangesAsync(Ct));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task Nobody_but_the_billing_system_can_reverse_an_invoice(bool invoice, bool reverse)
    {
        var (context, arrival, departure) = await FlightsAsync($"{nameof(Nobody_but_the_billing_system_can_reverse_an_invoice)}-{invoice}");
        await using var _c = context;
        await SeedStatusAsync(context, arrival, "INV");
        await SeedStatusAsync(context, departure, "INV");
        var rights = new StatusRights(invoice, reverse);

        await Assert.ThrowsAsync<BilledFlightException>(() =>
            Status<ArrivalFlight>(context, rights).HandleAsync(new UpdateFlightStatusCommand<ArrivalFlight>(arrival.Id, "COM"), Ct));
        context.ChangeTracker.Clear();
        await Assert.ThrowsAsync<BilledFlightException>(() =>
            Status<DepartureFlight>(context, rights).HandleAsync(new UpdateFlightStatusCommand<DepartureFlight>(departure.Id, "COM"), Ct));

        Assert.Equal("INV", await StoredAsync<ArrivalFlight>(context));
        Assert.Equal("INV", await StoredAsync<DepartureFlight>(context));
    }

    [Theory]
    [InlineData("SKD")]
    [InlineData("CNL")]
    [InlineData("LND")]
    public async Task Even_the_billing_system_cannot_move_an_invoiced_flight_anywhere_but_completed(string to)
    {
        var (context, arrival, _) = await FlightsAsync($"{nameof(Even_the_billing_system_cannot_move_an_invoiced_flight_anywhere_but_completed)}-{to}");
        await using var _c = context;
        await SeedStatusAsync(context, arrival, "INV");

        await Assert.ThrowsAsync<BilledFlightException>(() =>
            Status<ArrivalFlight>(context, _billingSystem).HandleAsync(new UpdateFlightStatusCommand<ArrivalFlight>(arrival.Id, to), Ct));

        Assert.Equal("INV", await StoredAsync<ArrivalFlight>(context));
    }

    [Fact]
    public async Task The_reverse_refuses_any_other_change_in_the_same_save()
    {
        var (context, arrival, _) = await FlightsAsync(nameof(The_reverse_refuses_any_other_change_in_the_same_save));
        await using var _c = context;
        await SeedStatusAsync(context, arrival, "INV");

        arrival.ReverseInvoice();
        arrival.UpdateComment("sneaked in");
        await Assert.ThrowsAsync<BilledFlightException>(() => context.SaveChangesAsync(Ct));
        Assert.Equal("INV", await StoredAsync<ArrivalFlight>(context));
    }

    [Fact]
    public async Task The_reverse_is_refused_when_a_child_row_changes_in_the_same_save()
    {
        var (context, arrival, _) = await FlightsAsync(nameof(The_reverse_is_refused_when_a_child_row_changes_in_the_same_save));
        await using var _c = context;
        await SeedStatusAsync(context, arrival, "INV");

        arrival.ReverseInvoice();
        context.Add(arrival.AddGate("G1"));
        await Assert.ThrowsAsync<BilledFlightException>(() => context.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task A_status_that_is_not_updatable_locks_its_flights()
    {
        var (context, arrival, _) = await FlightsAsync(nameof(A_status_that_is_not_updatable_locks_its_flights));
        await using var _c = context;
        var status = (FlightStatus)Activator.CreateInstance(typeof(FlightStatus), nonPublic: true)!;
        context.Entry(status).Property(s => s.Code).CurrentValue = "COM";
        context.Entry(status).Property(s => s.Name).CurrentValue = "Completed";
        context.Entry(status).Property(s => s.IsUpdatable).CurrentValue = false;
        context.Add(status);
        await SeedStatusAsync(context, arrival, "COM");

        arrival.UpdateComment("edit");
        await Assert.ThrowsAsync<BilledFlightException>(() => context.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task An_inbound_forbidden_status_is_dropped_with_a_warning_and_the_rest_of_the_message_applies()
    {
        var (context, arrival, _) = await FlightsAsync(nameof(An_inbound_forbidden_status_is_dropped_with_a_warning_and_the_rest_of_the_message_applies));
        await using var _c = context;
        await SeedStatusAsync(context, arrival, "LND");
        var logger = new ListLogger();

        await Service(context, logger: logger).PatchArrivalAsync(arrival,
            new ArrivalFlightUpdated("TK100", _noon, StatusCode: "CNL", TerminalCode: null, PaxTotal: 120), Ct);

        var stored = await context.Set<ArrivalFlight>().AsNoTracking().SingleAsync(Ct);
        Assert.Equal(("LND", 120), (stored.Status, stored.LoadInfo.PaxTotal));
        var warning = Assert.Single(logger.Entries, e => e.Level == LogLevel.Warning);
        Assert.Contains($"Flight {arrival.Id} ", warning.Message);
        Assert.Contains("LND to CNL", warning.Message);
    }

    [Fact]
    public async Task An_inbound_allowed_status_is_applied()
    {
        var (context, _, departure) = await FlightsAsync(nameof(An_inbound_allowed_status_is_applied));
        await using var _c = context;
        var logger = new ListLogger();

        await Service(context, logger: logger).PatchDepartureAsync(departure, new DepartureFlightUpdated("TK101", _noon.AddHours(2), FlightStatusCode: "OFB"), Ct);

        Assert.Equal("OFB", await StoredAsync<DepartureFlight>(context));
        Assert.DoesNotContain(logger.Entries, e => e.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task An_inbound_message_can_neither_set_nor_leave_invoiced()
    {
        var (context, arrival, departure) = await FlightsAsync(nameof(An_inbound_message_can_neither_set_nor_leave_invoiced));
        await using var _c = context;
        await SeedStatusAsync(context, arrival, "COM");
        var logger = new ListLogger();

        await Service(context, _billingSystem, logger).PatchArrivalAsync(arrival, new ArrivalFlightUpdated("TK100", _noon, StatusCode: "INV"), Ct);
        Assert.Equal("COM", await StoredAsync<ArrivalFlight>(context));
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("INV"));

        await SeedStatusAsync(context, departure, "INV");
        logger.Entries.Clear();
        await Service(context, _billingSystem, logger)
            .PatchDepartureAsync(departure, new DepartureFlightUpdated("TK101", _noon.AddHours(2), FlightStatusCode: "COM"), Ct);
        Assert.Equal("INV", await StoredAsync<DepartureFlight>(context));
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("INV to COM"));
    }

    private sealed class RoleMap : IUserPermissionService
    {
        public Task<IReadOnlySet<string>> GetPermissionsAsync(IReadOnlyCollection<string> roleNames, CancellationToken ct)
        {
            string[] view = [FlightPermissions.FlightView];
            string[] codes = roleNames.Contains("Viewer") ? view
                : roleNames.Contains("Operator") ? [.. view, FlightPermissions.FlightUpdate]
                : roleNames.Contains("Biller") ? [.. view, FlightPermissions.FlightUpdate, FlightPermissions.FlightInvoice]
                : roleNames.Contains("BillingSystem") ? [.. view, FlightPermissions.FlightUpdate, FlightPermissions.FlightInvoice, FlightPermissions.FlightInvoiceReverse]
                : [];
            return Task.FromResult<IReadOnlySet<string>>(codes.ToHashSet());
        }
    }

    private sealed class TestTenant : ITenantContext
    {
        public string TenantId => "test";
        public bool IsResolved => true;
        public string? GetSettingValue(string key) => null;
        public Task<string?> GetSettingValueAsync(string key, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public void Set(TenantInfo tenant) { }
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

    private static async Task<(WebApplication App, HttpClient Client, long ArrivalId)> StartAsync(string role, string arrivalStatus)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        var database = Guid.NewGuid().ToString();
        builder.Services.AddDbContext<AeroFlightDbContext>(o => o.UseInMemoryDatabase(database));
        builder.Services.AddScoped<IDataStoreContext>(sp => sp.GetRequiredService<AeroFlightDbContext>());
        builder.Services.AddScoped<IFlightDbContext>(sp => sp.GetRequiredService<AeroFlightDbContext>());
        builder.Services.AddMemoryCache();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<ITenantContext, TestTenant>();
        builder.Services.AddFlightApplication();
        builder.Services.AddScoped<IStatusRightsProvider, HttpStatusRightsProvider>();
        builder.Services.AddValidatorsFromAssemblyContaining<ArrivalCreateRequestValidator>();
        builder.Services.AddSingleton<IUserPermissionService, RoleMap>();
        builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        builder.Services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();
        builder.Services.AddAuthorization();
        builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, HeaderAuthentication>("test", _ => { });
        var app = builder.Build();
        app.UseMiddleware<RuleValidationExceptionMiddleware>();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapFlightEndpoints();
        app.MapFlightFieldEndpoints();

        long arrivalId;
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AeroFlightDbContext>();
            await SeedAsync(db);
            var (_, arrival) = await Creation(db).CreateArrivalAsync(new ArrivalFlightCreationInput("TK", "100", _noon, "LHR"), Ct);
            arrival!.FlightUpdateStatus(arrivalStatus);
            await db.SaveChangesAsync(Ct);
            arrivalId = arrival.Id;
        }

        await app.StartAsync(Ct);
        var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        client.DefaultRequestHeaders.Add("X-Test-Role", role);
        return (app, client, arrivalId);
    }

    private static async Task<string> StatusOfAsync(WebApplication app, long id)
    {
        await using var scope = app.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<AeroFlightDbContext>().Set<ArrivalFlight>().AsNoTracking().SingleAsync(f => f.Id == id, Ct)).Status;
    }

    private static Task<HttpResponseMessage> PutStatusAsync(HttpClient client, long id, string status) =>
        client.PutAsJsonAsync($"/api/flights/arrivals/{id}/status", new UpdateFlightStatusRequest(status), Ct);

    [Fact]
    public async Task The_api_answers_409_with_the_allowed_next_statuses_for_a_forbidden_change()
    {
        var (app, client, id) = await StartAsync("Operator", "AIR");
        await using var _ = app;

        var response = await PutStatusAsync(client, id, "CNL");
        var body = await response.Content.ReadAsStringAsync(Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("FLIGHT_STATUS_NOT_ALLOWED", body);
        Assert.Contains("Allowed next statuses: EST, LND, ONB, DIV.", body);
        Assert.Equal("AIR", await StatusOfAsync(app, id));
    }

    [Fact]
    public async Task The_api_applies_an_allowed_change()
    {
        var (app, client, id) = await StartAsync("Operator", "AIR");
        await using var _ = app;

        Assert.Equal(HttpStatusCode.OK, (await PutStatusAsync(client, id, "LND")).StatusCode);
        Assert.Equal("LND", await StatusOfAsync(app, id));
    }

    [Fact]
    public async Task The_api_refuses_invoicing_without_the_billing_permission_and_allows_it_with()
    {
        var (app, operatorClient, id) = await StartAsync("Operator", "COM");
        await using var _ = app;
        Assert.Equal(HttpStatusCode.Conflict, (await PutStatusAsync(operatorClient, id, "INV")).StatusCode);
        Assert.Equal("COM", await StatusOfAsync(app, id));

        using var biller = new HttpClient { BaseAddress = operatorClient.BaseAddress };
        biller.DefaultRequestHeaders.Add("X-Test-Role", "Biller");
        Assert.Equal(HttpStatusCode.OK, (await PutStatusAsync(biller, id, "INV")).StatusCode);
        Assert.Equal("INV", await StatusOfAsync(app, id));
    }

    [Fact]
    public async Task The_api_lets_only_the_billing_system_reverse_an_invoice()
    {
        var (app, biller, id) = await StartAsync("Biller", "INV");
        await using var _ = app;
        Assert.Equal(HttpStatusCode.Conflict, (await PutStatusAsync(biller, id, "COM")).StatusCode);
        Assert.Equal("INV", await StatusOfAsync(app, id));

        using var system = new HttpClient { BaseAddress = biller.BaseAddress };
        system.DefaultRequestHeaders.Add("X-Test-Role", "BillingSystem");
        Assert.Equal(HttpStatusCode.OK, (await PutStatusAsync(system, id, "COM")).StatusCode);
        Assert.Equal("COM", await StatusOfAsync(app, id));
    }

    [Fact]
    public async Task A_view_only_user_cannot_change_a_status()
    {
        var (app, viewer, id) = await StartAsync("Viewer", "SKD");
        await using var _ = app;

        Assert.Equal(HttpStatusCode.Forbidden, (await PutStatusAsync(viewer, id, "EST")).StatusCode);
        Assert.Equal("SKD", await StatusOfAsync(app, id));
    }
}
