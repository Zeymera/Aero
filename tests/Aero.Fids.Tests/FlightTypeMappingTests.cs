using Aero.Fids.Application;
using Aero.Fids.Application.Datasets;
using Aero.Fids.Application.FieldMappings;
using Aero.Fids.Application.FlightTypeMappings;
using Aero.Fids.Application.Flights;
using Aero.Fids.Application.ReferenceData;
using Aero.Fids.Application.Statuses;
using Aero.Fids.Domain.Flights;
using Aero.Fids.Domain.ReferenceData;
using Aero.Fids.Web.BackgroundServices;
using Aero.Fids.Web.Boards;
using Aero.Flight.Contracts.Topology;
using Aero.Shared.Domain;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text;
using System.Text.Json;

namespace Aero.Fids.Tests;

internal sealed class FakeFlightTypeMappings(params string[] codes) : IFlightTypeMappingRegistry
{
    public string[] Visible { get; set; } = codes;
    public string[] Hidden { get; set; } = [];

    public Task<IReadOnlyList<string>> GetRequestedCodesAsync(string tenantId, CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>(Visible);

    public Task<IReadOnlyList<string>> GetAllCodesAsync(string tenantId, CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>([.. Visible, .. Hidden]);

    public void Invalidate(string tenantId) { }
}

public class FlightTypeMappingTests
{
    private static FlightTypeMapping Row(string code, bool requested, string? category = "P") => FlightTypeMapping.Create(code, null, category, requested);

    [Fact]
    public void Without_rows_or_a_list_from_Flight_the_passenger_defaults_are_not_known_so_J_is_the_fallback()
    {
        Assert.Equal(["J"], FlightTypeSelection.RequestedCodes([], []));
    }

    [Fact]
    public void The_seeded_rows_request_C_and_J()
    {
        FlightTypeMapping[] rows = [.. FlightTypeDefaults.Passenger.Select(t => FlightTypeMapping.Create(t.Code, t.Name, t.Category, true))];

        Assert.Equal(["C", "J"], FlightTypeSelection.RequestedCodes(rows, []));
        Assert.Equal(["Charter Passenger", "Scheduled Passenger"], FlightTypeSelection.List(rows, []).Select(t => t.Name));
    }

    [Fact]
    public void A_type_from_Flight_without_a_row_is_requested_when_its_category_is_P()
    {
        FlightTypeInfo[] known =
        [
            new("J", "Scheduled Passenger", Category: "P"),
            new("C", "Charter Passenger", Category: "P"),
            new("F", "Scheduled Cargo", Category: "C"),
            new("X", "Unknown category"),
        ];

        Assert.Equal(["C", "J"], FlightTypeSelection.RequestedCodes([], known));
    }

    [Fact]
    public void A_saved_row_overrides_the_category_default_either_way()
    {
        FlightTypeInfo[] known = [new("J", "Scheduled Passenger", Category: "P"), new("C", "Charter Passenger", Category: "P"), new("F", "Cargo", Category: "C")];

        Assert.Equal(["C", "F"], FlightTypeSelection.RequestedCodes([Row("J", false), Row("F", true, "C")], known));
    }

    [Fact]
    public void A_saved_code_that_Flight_does_not_list_is_left_out_because_Flight_rejects_unknown_codes()
    {
        FlightTypeInfo[] known = [new("J", "Scheduled Passenger", Category: "P")];

        Assert.Equal(["J"], FlightTypeSelection.RequestedCodes([Row("J", true), Row("C", true)], known));
    }

    [Fact]
    public void Nothing_requested_falls_back_to_J_instead_of_an_empty_list()
    {
        Assert.Equal(["J"], FlightTypeSelection.RequestedCodes([Row("J", false), Row("C", false)], []));
    }

    [Fact]
    public void The_list_shows_saved_and_listed_types_once_each()
    {
        var list = FlightTypeSelection.List([Row("J", false)], [new("J", "Scheduled Passenger", Category: "P"), new("C", "Charter Passenger", Category: "P")]);

        Assert.Equal(["C", "J"], list.Select(t => t.Code));
        Assert.Equal([true, false], list.Select(t => t.Requested));
        Assert.Equal([false, true], list.Select(t => t.Saved));
        Assert.Equal("Scheduled Passenger", list[1].Name);
    }

    [Fact]
    public void The_metadata_reply_and_the_change_messages_fill_the_flight_types_of_the_reference_data()
    {
        var reply = JsonSerializer.Deserialize<ReferenceDatasetData>(
            """{"flighttypes":[{"code":"C","description":"Charter Passenger","category":"P"}]}""", new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal("P", Assert.Single(reply!.FlightTypes!).Category);

        var data = new TenantReferenceData([], [], [], [], new Dictionary<string, IReadOnlyList<ResourceInfo>>(), reply.FlightTypes);
        var changed = data.With(ReferenceEntities.FlightType, "created", "J", JsonDocument.Parse("""{"code":"J","description":"Scheduled Passenger","category":"P"}""").RootElement);
        Assert.Equal(["C", "J"], changed.FlightTypes.Select(t => t.Code).Order());

        var removed = changed.With(ReferenceEntities.FlightType, "deleted", "C", null);
        Assert.Equal(["J"], removed.FlightTypes.Select(t => t.Code));
    }

    [Fact]
    public void A_metadata_reply_without_flight_types_still_reads()
    {
        var reply = JsonSerializer.Deserialize<ReferenceDatasetData>("""{"airports":[]}""", new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Null(reply!.FlightTypes);
        Assert.Empty(new TenantReferenceData([], [], [], [], new Dictionary<string, IReadOnlyList<ResourceInfo>>(), reply.FlightTypes).FlightTypes);
    }

    [Fact]
    public void The_metadata_request_asks_for_the_flight_types_of_Flight()
    {
        Assert.Contains("flighttypes", FlightDatasetRequests.Metadata().Names!);
    }

    [Fact]
    public void What_Flight_lists_wins_over_a_seeded_row_and_the_list_shows_the_category()
    {
        var list = FlightTypeSelection.List([FlightTypeMapping.Create("C", "Old", "X", true)], [new("C", "Charter Passenger", Category: "P")]);

        var type = Assert.Single(list);
        Assert.Equal(("Charter Passenger", "P", true, true), (type.Name, type.Category, type.Requested, type.Saved));
    }

    [Fact]
    public void Flight_categories_F_and_O_are_not_requested_by_default_and_seeded_C_and_J_stay_without_a_list()
    {
        FlightTypeInfo[] known = [new("J", "Scheduled Passenger", Category: "P"), new("C", "Charter Passenger", Category: "P"), new("F", "Cargo", Category: "F"), new("X", "Other", Category: "O")];
        Assert.Equal(["C", "J"], FlightTypeSelection.RequestedCodes([], known));

        FlightTypeMapping[] seeded = [.. FlightTypeDefaults.Passenger.Select(t => FlightTypeMapping.Create(t.Code, t.Name, t.Category, true))];
        Assert.Equal(["C", "J"], FlightTypeSelection.RequestedCodes(seeded, []));
    }

    [Fact]
    public void A_flighttypes_reply_in_camelCase_from_Flight_reads_with_its_category()
    {
        var reply = JsonSerializer.Deserialize<ReferenceDatasetData>(
            """{"flighttypes":[{"code":"C","description":"Charter Passenger","displayCode":"C","category":"P"},{"code":"F","description":"Cargo","category":"F"}]}""",
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Equal(["P", "F"], reply!.FlightTypes!.Select(t => t.Category));
    }

    [Fact]
    public void The_flights_request_carries_every_requested_type()
    {
        var filters = FlightDatasetRequests.Flights(FlightTypes.Departure, new DateOnly(2026, 12, 28), ["C", "J"]);

        Assert.Equal(["C", "J"], filters.FlightTypeCodes);
        Assert.Equal("D", filters.Direction);
    }

    [Fact]
    public void The_field_mapper_reads_the_flight_type_code()
    {
        var mapper = FlightFieldMapper.Build(
        [
            FieldMapping.Create(FidsFlightFields.FlightId, null, "id"),
            FieldMapping.Create(FidsFlightFields.FlightType, null, "type"),
            FieldMapping.Create(FidsFlightFields.FlightTypeCode, null, "flight.flightTypeCode"),
        ]);

        var flight = mapper.Map(JsonDocument.Parse("""{"id":1,"type":"Arrival","flight":{"flightTypeCode":"c"}}""").RootElement, StatusMapper.Build([]));
        Assert.Equal("C", flight!.FlightTypeCode);

        var without = mapper.Map(JsonDocument.Parse("""{"id":1,"type":"Arrival"}""").RootElement, StatusMapper.Build([]));
        Assert.Null(without!.FlightTypeCode);
    }

    [Fact]
    public void AllCodes_are_every_type_Flight_lists_and_without_a_list_the_saved_and_requested_ones()
    {
        FlightTypeInfo[] known = [new("J", "Scheduled Passenger", Category: "P"), new("C", "Charter Passenger", Category: "P"), new("F", "Cargo", Category: "F")];

        Assert.Equal(["C", "F", "J"], FlightTypeSelection.AllCodes([Row("J", true), Row("X", true)], known));
        Assert.Equal(["J", "X"], FlightTypeSelection.AllCodes([Row("J", true), Row("X", false)], []));
        Assert.True(FlightTypeSelection.IsVisible(null, ["J"]));
        Assert.True(FlightTypeSelection.IsVisible("j", ["J"]));
        Assert.False(FlightTypeSelection.IsVisible("S", ["J"]));
    }

    private sealed class LiveHarness : IDisposable
    {
        private const string _tenant = FakeFidsTenantStore.TenantId;
        private readonly ServiceProvider _services;
        private readonly FlightUpdatesConsumer _consumer;

        public LiveHarness(params string[] visible)
        {
            _services = new ServiceCollection().AddLogging().AddSignalR().Services.BuildServiceProvider();
            var hub = _services.GetRequiredService<IHubContext<BoardHub>>();
            var zones = new TenantTimeZones();
            Store = new FlightBoardStore(new FakeClock(new(2026, 12, 2, 8, 0, 0, TimeSpan.Zero)), zones);
            var mappings = new Mappings();
            var names = new NoNames();
            Types = new FakeFlightTypeMappings(visible);
            _consumer = new FlightUpdatesConsumer(null!, Store, mappings, mappings, Types, names, hub, zones,
                new BoardPublisher(hub, Store, mappings, names, NullLogger<BoardPublisher>.Instance), NullLogger<FlightUpdatesConsumer>.Instance);
        }

        public FlightBoardStore Store { get; }
        public FakeFlightTypeMappings Types { get; }

        public Task Send(string? typeCode) => _consumer.ApplyAsync(
            new(_tenant, $"{_tenant}.{RoutingKeys.Outbound.FlightArrivalCreated}",
                Encoding.UTF8.GetBytes($$"""{"id":7,"type":"Arrival","date":"2026-12-02","sta":"2026-12-02T10:00:00+00:00","tc":{{(typeCode is null ? "null" : $"\"{typeCode}\"")}}}"""),
                Guid.NewGuid()),
            TestContext.Current.CancellationToken);

        public int Shown => Store.GetBoard(_tenant, FlightTypes.Arrival).Count;
        public bool Held => Store.TryGetExisting(_tenant, FlightTypes.Arrival, 7, out _);

        public void Dispose()
        {
            _consumer.Dispose();
            _services.Dispose();
        }
    }

    [Fact]
    public async Task A_flight_whose_type_changes_to_a_hidden_type_leaves_the_board_but_stays_held_and_returns_when_visible_again()
    {
        using var h = new LiveHarness("C", "J");

        await h.Send("F");   // Ferry: hidden from the start
        Assert.Equal(0, h.Shown);
        Assert.True(h.Held);

        await h.Send("C");   // Charter: shown
        Assert.Equal(1, h.Shown);

        await h.Send("S");   // Shuttle: not visible, the flight goes off the board
        Assert.Equal(0, h.Shown);
        Assert.True(h.Held);
        Assert.Empty(h.Store.GetAll(FakeFidsTenantStore.TenantId));

        await h.Send("J");   // visible again
        Assert.Equal(1, h.Shown);
    }

    [Fact]
    public async Task A_hidden_flight_is_held_but_not_shown()
    {
        using var h = new LiveHarness("J");
        await h.Send("S");

        Assert.False(h.Store.TryGetShown(FakeFidsTenantStore.TenantId, FlightTypes.Arrival, 7, out _));
        Assert.True(h.Store.TryGetExisting(FakeFidsTenantStore.TenantId, FlightTypes.Arrival, 7, out _));
    }

    [Theory(DisplayName = "A live update is shown only for a visible flight type, and one that is not visible leaves the board")]
    [InlineData("C", true)]
    [InlineData("J", true)]
    [InlineData("F", false)]
    [InlineData(null, true)]
    public async Task Live_updates(string? typeCode, bool onBoard)
    {
        const string tenant = FakeFidsTenantStore.TenantId;
        await using var services = new ServiceCollection().AddLogging().AddSignalR().Services.BuildServiceProvider();
        var hub = services.GetRequiredService<IHubContext<BoardHub>>();
        var zones = new TenantTimeZones();
        var store = new FlightBoardStore(new FakeClock(new(2026, 12, 2, 8, 0, 0, TimeSpan.Zero)), zones);
        var mappings = new Mappings();
        var names = new NoNames();
        using var consumer = new FlightUpdatesConsumer(null!, store, mappings, mappings, new FakeFlightTypeMappings("C", "J"), names, hub, zones,
            new BoardPublisher(hub, store, mappings, names, NullLogger<BoardPublisher>.Instance), NullLogger<FlightUpdatesConsumer>.Instance);
        var key = $"{tenant}.{RoutingKeys.Outbound.FlightArrivalCreated}";
        var body = Encoding.UTF8.GetBytes(
            $$"""{"id":7,"type":"Arrival","date":"2026-12-02","sta":"2026-12-02T10:00:00+00:00","tc":{{(typeCode is null ? "null" : $"\"{typeCode}\"")}}}""");

        await consumer.ApplyAsync(new(tenant, key, body, Guid.NewGuid()), TestContext.Current.CancellationToken);

        Assert.Equal(onBoard ? 1 : 0, store.GetBoard(tenant, FlightTypes.Arrival).Count);
    }

    private sealed class Mappings : IFieldMappingRegistry, IStatusMappingRegistry
    {
        private static readonly FlightFieldMapper _fields = FlightFieldMapper.Build(
        [
            FieldMapping.Create(FidsFlightFields.FlightId, null, "id"),
            FieldMapping.Create(FidsFlightFields.FlightType, null, "type"),
            FieldMapping.Create(FidsFlightFields.FlightDate, null, "date"),
            FieldMapping.Create(FidsFlightFields.ScheduledTime, null, "sta"),
            FieldMapping.Create(FidsFlightFields.FlightTypeCode, null, "tc"),
        ]);

        Task<FlightFieldMapper> IFieldMappingRegistry.GetMapperAsync(string tenantId, CancellationToken ct) => Task.FromResult(_fields);
        Task<StatusMapper> IStatusMappingRegistry.GetMapperAsync(string tenantId, CancellationToken ct) => Task.FromResult(StatusMapper.Build([]));
        public void Invalidate(string tenantId) { }
    }

    private sealed class NoNames : IReferenceDataStore
    {
        public Task<bool> EnsureLoadedAsync(string tenantId, CancellationToken ct) => Task.FromResult(true);
        public Task<ReferenceLoadResult> ReloadAsync(string tenantId, CancellationToken ct) => Task.FromResult(new ReferenceLoadResult(true, null));
        public Task<ReferenceLoadResult> ReloadAsync(string tenantId, IReadOnlyCollection<string> names, CancellationToken ct) => Task.FromResult(new ReferenceLoadResult(true, null));
        public bool IsLoaded(string tenantId) => true;
        public IReadOnlyCollection<string> LoadedTenants => [];
        public TenantReferenceData Get(string tenantId) => TenantReferenceData.Empty;
        public bool Apply(string tenantId, string entity, string operation, string code, JsonElement? data) => false;
    }
}
