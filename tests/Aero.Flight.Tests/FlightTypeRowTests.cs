using Aero.Flight.Application.Datasets;
using Aero.Flight.Application.OpsFlights.Queries;
using Aero.Flight.Contracts.Datasets;
using Aero.Flight.Domain.Ops;
using Aero.Flight.Infrastructure.Persistence;
using Aero.Flight.Infrastructure.Persistence.Interceptors;
using Aero.Shared.Application;
using Aero.Shared.Application.Managers;
using Aero.Shared.Application.Tenancy;
using Aero.Shared.Contracts.Tenancy;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using System.Text.Json;

namespace Aero.Flight.Tests;

public class FlightTypeRowTests
{
    private static readonly DateTimeOffset _time = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly _day = DateOnly.FromDateTime(_time.UtcDateTime);

    private sealed class Keys : ISequenceKeyAllocator
    {
        private long _next = 1000;

        public Task AssignAsync(DbContext context, IReadOnlyCollection<EntityEntry> added, CancellationToken ct)
        {
            foreach (var entry in added)
            {
                var id = entry.Property("Id");
                id.CurrentValue = _next++;
                id.IsTemporary = false;
            }

            return Task.CompletedTask;
        }
    }

    private sealed class Config : IAeroConfigManager
    {
        public Task<string?> GetAsync(string configurationName, CancellationToken ct) => Task.FromResult<string?>(null);
        public Task<int> GetIntAsync(string configurationName, int fallback, CancellationToken ct) => Task.FromResult(fallback);
        public Task<IReadOnlyDictionary<string, string>> GetByPrefixAsync(string prefix, CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());
        public Task SetAsync(string configurationName, string value, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class Tenant : ITenantContext
    {
        public string TenantId => "t";
        public bool IsResolved => true;
        public string? GetSettingValue(string key) => "ZMA";
        public Task<string?> GetSettingValueAsync(string key, CancellationToken cancellationToken = default) => Task.FromResult<string?>("ZMA");
        public void Set(TenantInfo tenant) => throw new NotSupportedException();
    }

    private sealed class Capture : IQueryHandler<GetFlightsQuery, PagedResult<MergedFlightRow>>
    {
        public GetFlightsQuery? Query { get; private set; }

        public Task<PagedResult<MergedFlightRow>> HandleAsync(GetFlightsQuery query, CancellationToken ct)
        {
            Query = query;
            return Task.FromResult(new PagedResult<MergedFlightRow>([], 1, 1, 0));
        }
    }

    private static async Task<AeroFlightDbContext> SeedAsync(string database)
    {
        var context = new AeroFlightDbContext(new DbContextOptionsBuilder<AeroFlightDbContext>().UseInMemoryDatabase(database)
            .AddInterceptors(new FlightOutboxInterceptor(new HttpContextAccessor(), TimeProvider.System, new Keys())).Options);
        var charterArrival = ArrivalFlight.Create("TK", "10", _time, "LHR", "D");
        charterArrival.UpdateFlightTypeCode("C");
        var freightDeparture = DepartureFlight.Create("TK", "11", _time.AddHours(1), "LHR", "D");
        freightDeparture.UpdateFlightTypeCode("F");
        context.AddRange(
            charterArrival,
            freightDeparture,
            ArrivalFlight.Create("TK", "20", _time.AddHours(2), "LHR", "D"),
            DepartureFlight.Create("TK", "21", _time.AddHours(3), "LHR", "D"));
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return context;
    }

    private static Task<PagedResult<MergedFlightRow>> ListAsync(AeroFlightDbContext context, IReadOnlyList<string>? types) =>
        new GetFlightsQueryHandler(context, new Tenant(), new Config(), TimeProvider.System).HandleAsync(
            new GetFlightsQuery(_day, _day, null, null, null, null, null, null, types, 1, null), TestContext.Current.CancellationToken);

    [Fact]
    public async Task Rows_carry_the_flight_type_code_of_each_side_and_null_for_the_absent_side()
    {
        await using var context = await SeedAsync(nameof(Rows_carry_the_flight_type_code_of_each_side_and_null_for_the_absent_side));

        var rows = (await ListAsync(context, null)).Items;

        var charter = rows.Single(r => r.ArrivalFlightNumber == "10");
        Assert.Equal("C", charter.ArrivalFlightTypeCode);
        Assert.Null(charter.DepartureFlightTypeCode);
        var freight = rows.Single(r => r.DepartureFlightNumber == "11");
        Assert.Null(freight.ArrivalFlightTypeCode);
        Assert.Equal("F", freight.DepartureFlightTypeCode);
        Assert.Equal("J", rows.Single(r => r.ArrivalFlightNumber == "20").ArrivalFlightTypeCode);
        Assert.Equal("J", rows.Single(r => r.DepartureFlightNumber == "21").DepartureFlightTypeCode);
    }

    [Fact]
    public async Task A_linked_pair_carries_both_type_codes()
    {
        await using var context = await SeedAsync(nameof(A_linked_pair_carries_both_type_codes));
        var arrival = await context.Set<ArrivalFlight>().SingleAsync(a => a.FlightNumber == "20", TestContext.Current.CancellationToken);
        var departure = await context.Set<DepartureFlight>().SingleAsync(d => d.FlightNumber == "11", TestContext.Current.CancellationToken);
        arrival.LinkDepartureFlight(departure.Id);
        departure.LinkArrivalFlight(arrival.Id);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var row = (await ListAsync(context, null)).Items.Single(r => r.ArrivalFlightNumber == "20");

        Assert.Equal("J", row.ArrivalFlightTypeCode);
        Assert.Equal("F", row.DepartureFlightTypeCode);
    }

    [Fact]
    public async Task A_missing_or_empty_type_filter_returns_all_types_and_an_explicit_one_still_filters()
    {
        await using var context = await SeedAsync(nameof(A_missing_or_empty_type_filter_returns_all_types_and_an_explicit_one_still_filters));

        Assert.Equal(4, (await ListAsync(context, null)).Items.Count);
        Assert.Equal(4, (await ListAsync(context, [])).Items.Count);
        var charter = (await ListAsync(context, ["C"])).Items.Single();
        Assert.Equal("10", charter.ArrivalFlightNumber);
        Assert.Equal(2, (await ListAsync(context, ["C", "F", "X"])).Items.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_dataset_provider_asks_for_all_types_when_the_filter_is_empty(bool omitted)
    {
        var capture = new Capture();
        var types = omitted ? null : Array.Empty<string>();
        await new FlightsDatasetProvider(capture).LoadAsync(new DatasetFilters(_day, _day, "A", types, null, null), TestContext.Current.CancellationToken);

        Assert.Null(capture.Query!.FlightTypeCodes);
    }

    [Fact]
    public async Task The_dataset_provider_passes_an_explicit_list_upper_cased()
    {
        var capture = new Capture();
        await new FlightsDatasetProvider(capture).LoadAsync(new DatasetFilters(_day, _day, "A", [" c", "j"], null, null), TestContext.Current.CancellationToken);

        Assert.Equal(["C", "J"], capture.Query!.FlightTypeCodes);
    }

    [Fact]
    public void The_type_codes_serialize_in_camel_case_after_the_existing_fields()
    {
        var json = JsonSerializer.Serialize(new MergedFlightRow(null, null, "TK1", null, null, null, null, _day, null, null, null, null, null, null,
            null, null, null, null, null, null, null, null, null, null, null, null, null, ArrivalFlightTypeCode: "C"), new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Contains("\"arrivalFlightTypeCode\":\"C\"", json);
        Assert.Contains("\"departureFlightTypeCode\":null", json);
    }

    [Fact]
    public async Task Rows_carry_on_block_and_take_off_with_their_offsets_and_null_when_not_set_or_the_side_is_absent()
    {
        await using var context = await SeedAsync(nameof(Rows_carry_on_block_and_take_off_with_their_offsets_and_null_when_not_set_or_the_side_is_absent));
        var onBlock = new DateTimeOffset(2026, 12, 2, 12, 5, 0, TimeSpan.FromHours(3));
        var takeOff = new DateTimeOffset(2026, 12, 2, 13, 20, 0, TimeSpan.FromHours(3));
        var arrival = await context.Set<ArrivalFlight>().SingleAsync(a => a.FlightNumber == "20", TestContext.Current.CancellationToken);
        var departure = await context.Set<DepartureFlight>().SingleAsync(d => d.FlightNumber == "11", TestContext.Current.CancellationToken);
        arrival.RecordOnBlock(onBlock);
        departure.RecordTakeOff(takeOff);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var rows = (await ListAsync(context, null)).Items;

        var arrivalRow = rows.Single(r => r.ArrivalFlightNumber == "20");
        Assert.Equal(onBlock, arrivalRow.ArrivalOnBlock);
        Assert.Equal(onBlock.Offset, arrivalRow.ArrivalOnBlock!.Value.Offset);
        Assert.Null(arrivalRow.DepartureTakeOff);
        var departureRow = rows.Single(r => r.DepartureFlightNumber == "11");
        Assert.Equal(takeOff, departureRow.DepartureTakeOff);
        Assert.Equal(takeOff.Offset, departureRow.DepartureTakeOff!.Value.Offset);
        Assert.Null(departureRow.ArrivalOnBlock);
        var unset = rows.Single(r => r.ArrivalFlightNumber == "10");
        Assert.Null(unset.ArrivalOnBlock);
        Assert.Null(rows.Single(r => r.DepartureFlightNumber == "21").DepartureTakeOff);
    }

    [Fact]
    public async Task A_linked_pair_carries_both_actual_times()
    {
        await using var context = await SeedAsync(nameof(A_linked_pair_carries_both_actual_times));
        var arrival = await context.Set<ArrivalFlight>().SingleAsync(a => a.FlightNumber == "20", TestContext.Current.CancellationToken);
        var departure = await context.Set<DepartureFlight>().SingleAsync(d => d.FlightNumber == "11", TestContext.Current.CancellationToken);
        arrival.LinkDepartureFlight(departure.Id);
        departure.LinkArrivalFlight(arrival.Id);
        arrival.RecordOnBlock(_time.AddHours(2));
        departure.RecordTakeOff(_time.AddHours(4));
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var row = (await ListAsync(context, null)).Items.Single(r => r.ArrivalFlightNumber == "20");

        Assert.Equal(_time.AddHours(2), row.ArrivalOnBlock);
        Assert.Equal(_time.AddHours(4), row.DepartureTakeOff);
    }

    [Fact]
    public void The_actual_times_serialize_in_camel_case_at_the_end_of_the_row()
    {
        var onBlock = new DateTimeOffset(2026, 12, 2, 12, 5, 0, TimeSpan.FromHours(3));
        var json = JsonSerializer.Serialize(new MergedFlightRow(null, null, "TK1", null, null, null, null, _day, null, null, null, null, null, null,
            null, null, null, null, null, null, null, null, null, null, null, null, null, ArrivalOnBlock: onBlock), new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.EndsWith("\"arrivalOnBlock\":\"2026-12-02T12:05:00+03:00\",\"departureTakeOff\":null}", json);
    }
}
