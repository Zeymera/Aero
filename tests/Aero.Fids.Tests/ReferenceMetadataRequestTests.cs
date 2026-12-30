using Aero.Fids.Application;
using Aero.Fids.Application.Datasets;
using Aero.Fids.Application.ReferenceData;
using Aero.Fids.Domain.ReferenceData;
using Aero.Flight.Contracts.Datasets;
using Microsoft.Extensions.Logging.Abstractions;

namespace Aero.Fids.Tests;

public class ReferenceMetadataRequestTests
{
    private const string _tenantId = "LTBA";
    private static readonly DateTimeOffset _now = new(2026, 12, 28, 9, 0, 0, TimeSpan.Zero);

    private sealed class Fixture
    {
        public FakeClock Clock { get; } = new(_now);
        public FakeMetadata Api { get; } = new();
        public DatasetRequestLog Log { get; }
        public ReferenceDataStore Store { get; }

        public Fixture() =>
            Store = new ReferenceDataStore(Api, new TenantTimeZones(), Log = new DatasetRequestLog(Clock), Clock, NullLogger<ReferenceDataStore>.Instance);

        public async Task<Fixture> LoadedAsync()
        {
            Assert.True(await Store.EnsureLoadedAsync(_tenantId, TestContext.Current.CancellationToken));
            Api.Requests.Clear();
            Clock.Advance(TimeSpan.FromMinutes(10));
            return this;
        }
    }

    [Fact]
    public async Task Only_the_chosen_lists_are_requested_and_only_those_are_replaced()
    {
        var f = await new Fixture().LoadedAsync();
        f.Api.Airports = [new AirportInfo("NEW", null, null, "New", null, null)];
        f.Api.Airlines = [];

        var result = await f.Store.ReloadAsync(_tenantId, [MetadataDatasetNames.Airports, MetadataDatasetNames.Gates], TestContext.Current.CancellationToken);

        Assert.Equal([MetadataDatasetNames.Airports, MetadataDatasetNames.Gates], Assert.Single(f.Api.Requests).Names);
        Assert.True(result.Loaded);
        Assert.Equal([MetadataDatasetNames.Airports, MetadataDatasetNames.Gates], result.Lists!.Select(l => l.Name));
        Assert.Equal(["NEW"], f.Store.Get(_tenantId).Airports.Select(a => a.Code));
        Assert.Equal(["ZA"], f.Store.Get(_tenantId).Airlines.Select(a => a.Code)); // not requested: untouched
    }

    [Fact]
    public async Task A_list_the_reply_leaves_out_fails_and_keeps_its_old_rows_while_the_others_update()
    {
        var f = await new Fixture().LoadedAsync();
        f.Api.Airports = [new AirportInfo("NEW", null, null, "New", null, null)];
        f.Api.Omit = [MetadataDatasetNames.Terminals];

        var result = await f.Store.ReloadAsync(_tenantId, [MetadataDatasetNames.Airports, MetadataDatasetNames.Terminals], TestContext.Current.CancellationToken);

        Assert.True(result.Loaded);
        Assert.Null(result.Failure);
        var airports = result.Lists!.Single(l => l.Name == MetadataDatasetNames.Airports);
        Assert.True(airports.Loaded);
        Assert.Equal(1, airports.Count);
        var terminals = result.Lists!.Single(l => l.Name == MetadataDatasetNames.Terminals);
        Assert.False(terminals.Loaded);
        Assert.Equal(1, terminals.Count);
        Assert.NotNull(terminals.Error);
        Assert.Equal(["NEW"], f.Store.Get(_tenantId).Airports.Select(a => a.Code));
        Assert.Equal(["T1"], f.Store.Get(_tenantId).Terminals.Select(t => t.Code));
        Assert.True(f.Log.Get(_tenantId, MetadataDatasetNames.Airports)!.Succeeded);
        Assert.False(f.Log.Get(_tenantId, MetadataDatasetNames.Terminals)!.Succeeded);
    }

    [Fact]
    public async Task A_rejected_request_fails_every_requested_list_with_the_reason_of_Flight_and_keeps_all_data()
    {
        var f = await new Fixture().LoadedAsync();
        f.Api.Failure = new DatasetFailure(DatasetErrorCodes.ValidationFailed, "The request is not valid.", false, ["filters.names: unknown name."]);

        var result = await f.Store.ReloadAsync(_tenantId, [MetadataDatasetNames.Airports, MetadataDatasetNames.Gates], TestContext.Current.CancellationToken);

        Assert.False(result.Loaded);
        Assert.Equal(DatasetErrorCodes.ValidationFailed, result.Failure!.Code);
        Assert.All(result.Lists!, l =>
        {
            Assert.False(l.Loaded);
            Assert.Contains("filters.names: unknown name.", l.Error);
        });
        Assert.Equal(1, result.Lists!.Single(l => l.Name == MetadataDatasetNames.Airports).Count); // the old rows
        Assert.Equal(["ZME"], f.Store.Get(_tenantId).Airports.Select(a => a.Code));
        Assert.False(f.Log.Get(_tenantId, MetadataDatasetNames.Gates)!.Succeeded);
    }

    [Fact]
    public async Task A_tenant_that_holds_no_data_gets_every_list_whatever_was_chosen()
    {
        var f = new Fixture();

        var result = await f.Store.ReloadAsync(_tenantId, [MetadataDatasetNames.Gates], TestContext.Current.CancellationToken);

        Assert.Equal(MetadataDatasetNames.All, Assert.Single(f.Api.Requests).Names);
        Assert.Equal(MetadataDatasetNames.All.Count, result.Lists!.Count);
        Assert.Equal(["ZME"], f.Store.Get(_tenantId).Airports.Select(a => a.Code));
    }

    [Fact]
    public async Task The_last_request_per_list_has_its_time_row_count_and_the_time_of_the_last_success()
    {
        var f = new Fixture();
        await f.Store.EnsureLoadedAsync(_tenantId, TestContext.Current.CancellationToken);

        var first = f.Log.Get(_tenantId, MetadataDatasetNames.Airlines)!;
        Assert.True(first.Succeeded);
        Assert.Equal(1, first.Count);
        Assert.Equal(_now, first.At);
        Assert.Equal(_now, first.LoadedAt);
        Assert.Null(f.Log.Get(_tenantId, TrackedDatasets.Arrivals)); // never requested

        f.Clock.Advance(TimeSpan.FromHours(1));
        f.Api.Failure = new DatasetFailure(DatasetFailureCodes.Timeout, "No answer.", true, []);
        await f.Store.ReloadAsync(_tenantId, [MetadataDatasetNames.Airlines], TestContext.Current.CancellationToken);

        var second = f.Log.Get(_tenantId, MetadataDatasetNames.Airlines)!;
        Assert.False(second.Succeeded);
        Assert.Equal(_now.AddHours(1), second.At);
        Assert.Equal(_now, second.LoadedAt);
        Assert.Equal(1, second.Count);
        Assert.Contains("No answer.", second.Error);
        Assert.Null(f.Log.Get("OTHER", MetadataDatasetNames.Airlines)); // per tenant
    }

    [Fact]
    public async Task The_check_in_classes_are_requested_with_the_other_lists_and_only_the_active_rows_are_kept_in_order()
    {
        var f = await new Fixture().LoadedAsync();

        var result = await f.Store.ReloadAsync(_tenantId, [MetadataDatasetNames.CounterClasses], TestContext.Current.CancellationToken);

        Assert.Equal([MetadataDatasetNames.CounterClasses], Assert.Single(f.Api.Requests).Names);
        var list = Assert.Single(result.Lists!);
        Assert.Equal((true, 2), (list.Loaded, list.Count));
        Assert.Equal(["NORMAL", "BUSINESS"], f.Store.Get(_tenantId).CounterClasses.Select(c => c.Code));
        Assert.Equal("NORMAL", f.Store.Get(_tenantId).DefaultCounterClass!.Code);
        Assert.Equal(2, f.Log.Get(_tenantId, MetadataDatasetNames.CounterClasses)!.Count);
    }

    private sealed class FakeMetadata : IDatasetClient
    {
        public List<DatasetFilters> Requests { get; } = [];
        public DatasetFailure? Failure { get; set; }
        public IReadOnlyList<string> Omit { get; set; } = [];
        public IReadOnlyList<AirportInfo> Airports { get; set; } = [new AirportInfo("ZME", null, null, "Zeta East", null, null)];
        public IReadOnlyList<AirlineInfo> Airlines { get; set; } = [new AirlineInfo("ZA", null, null, "Zeta Air", null)];

        public Task<DatasetResult<T>> RequestAsync<T>(string tenantId, string dataset, DatasetFilters filters, CancellationToken ct)
        {
            Requests.Add(filters);
            if (Failure is { } failure)
                return Task.FromResult(new DatasetResult<T>(default, null, 0, failure));

            // Like Flight: only the requested lists are in the reply.
            bool Sent(string name) => filters.Names!.Contains(name) && !Omit.Contains(name);
            var data = new ReferenceDatasetData(
                Sent(MetadataDatasetNames.Airports) ? Airports : null,
                Sent(MetadataDatasetNames.Airlines) ? Airlines : null,
                Sent(MetadataDatasetNames.Countries) ? [new CountryInfo("ZZ", "Zetaland")] : null,
                Sent(MetadataDatasetNames.Terminals) ? [new TerminalInfo("T1", "Main")] : null,
                Sent(MetadataDatasetNames.Gates) ? [new ResourceInfo("A1", "T1", null)] : null,
                Sent(MetadataDatasetNames.Counters) ? [] : null,
                Sent(MetadataDatasetNames.ArrivalBelts) ? [] : null,
                Sent(MetadataDatasetNames.DepartureBelts) ? [] : null,
                Sent(MetadataDatasetNames.ParkPositions) ? [] : null,
                Sent(MetadataDatasetNames.FlightTypes) ? [new FlightTypeInfo("J", "Scheduled", null, "P")] : null,
                Sent(MetadataDatasetNames.CounterClasses)
                    ? [new CounterClassInfo("BUSINESS", "Business", false, 20), new CounterClassInfo("OLD", "Old", false, 5, false), new CounterClassInfo("NORMAL", "Normal", true, 10)]
                    : null);
            return Task.FromResult(new DatasetResult<T>((T)(object)data, "UTC", 0, null));
        }
    }
}
