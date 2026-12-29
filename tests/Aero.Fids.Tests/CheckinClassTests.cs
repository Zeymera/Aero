using System.Text.Json;
using Aero.Fids.Application.Datasets;
using Aero.Fids.Application.FieldMappings;
using Aero.Fids.Application.ReferenceData;
using Aero.Fids.Application.Statuses;
using Aero.Fids.Domain.Flights;
using Aero.Fids.Domain.ReferenceData;
using Aero.Fids.Web.Boards;
using Aero.Shared.Domain;

namespace Aero.Fids.Tests;

// The check-in class of a counter: Flight's checkinclasses list (active rows only), the class code of a counter row, and what screens get.
public class CheckinClassTests
{
    private static readonly JsonSerializerOptions _web = new(JsonSerializerDefaults.Web);

    private static readonly CheckinClassInfo[] _classes =
    [
        new("PRIORITY", "Priority", false, 40),
        new("NORMAL", "Normal", true, 10),
        new("FIRST", "First Class", false, 30, IsActive: false),
        new("BUSINESS", "Business", false, 20),
    ];

    private static TenantReferenceData Reference(IReadOnlyList<CheckinClassInfo>? classes = null) =>
        new([], [], [], [], new Dictionary<string, IReadOnlyList<ResourceInfo>>(), null, classes ?? _classes);

    private static FidsFlight Departure(params FidsResource[] resources) => Flights.Make(1, FlightTypes.Departure, resources: resources);

    private static FidsResource Counter(string code, string? checkinClass) =>
        new(ResourceKinds.Counter, code, null, null, CheckinClassCode: checkinClass);

    private static FlightFieldMapper Mapper() => FlightFieldMapper.Build(
    [
        FieldMapping.Create(FidsFlightFields.FlightId, null, "id"),
        FieldMapping.Create(FidsFlightFields.FlightType, null, "type"),
        FieldMapping.Create(FidsFlightFields.Counters, null, "countersResources[].resource.code"),
        FieldMapping.Create(FidsFlightFields.CounterCheckinClassCodes, null, "countersResources[].resource.checkinClassCode"),
    ]);

    private static FidsFlight Map(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return Mapper().Map(doc.RootElement, StatusMapper.Build([]))!;
    }

    [Fact]
    public void The_metadata_request_asks_for_the_check_in_classes_and_the_reply_reads_them()
    {
        Assert.Contains("checkinclasses", FlightDatasetRequests.Metadata().Names!);

        var reply = JsonSerializer.Deserialize<ReferenceDatasetData>(
            """{"checkinclasses":[{"code":"NORMAL","description":"Normal","isDefault":true,"sortOrder":10,"isActive":true},{"code":"OLD","description":"Old","isDefault":false,"sortOrder":5,"isActive":false}]}""",
            _web)!;

        Assert.Equal(["NORMAL", "OLD"], reply.CheckinClasses!.Select(c => c.Code));
        Assert.True(reply.CheckinClasses![0].IsDefault);
    }

    [Fact]
    public void A_reply_without_check_in_classes_still_reads()
    {
        var reply = JsonSerializer.Deserialize<ReferenceDatasetData>("""{"airports":[]}""", _web)!;

        Assert.Null(reply.CheckinClasses);
        Assert.Empty(Reference([]).CheckinClasses);
        Assert.Empty(new TenantReferenceData([], [], [], [], new Dictionary<string, IReadOnlyList<ResourceInfo>>()).CheckinClasses);
    }

    [Fact]
    public void Inactive_rows_are_dropped_and_the_rest_are_in_sort_order()
    {
        var data = Reference();

        Assert.Equal(["NORMAL", "BUSINESS", "PRIORITY"], data.CheckinClasses.Select(c => c.Code));
        Assert.Null(data.FindCheckinClass("FIRST"));
        Assert.Equal("NORMAL", data.DefaultCheckinClass!.Code);
    }

    [Fact]
    public void A_change_message_adds_updates_and_removes_a_class_and_an_inactive_one_leaves_the_list()
    {
        var data = Reference();

        var added = data.With(ReferenceEntities.CheckinClass, "created", "VIP", JsonDocument.Parse("""{"code":"VIP","description":"VIP","isDefault":false,"sortOrder":5,"isActive":true}""").RootElement);
        Assert.Equal(["VIP", "NORMAL", "BUSINESS", "PRIORITY"], added.CheckinClasses.Select(c => c.Code));

        var switchedOff = added.With(ReferenceEntities.CheckinClass, "updated", "VIP", JsonDocument.Parse("""{"code":"VIP","description":"VIP","isDefault":false,"sortOrder":5,"isActive":false}""").RootElement);
        Assert.DoesNotContain(switchedOff.CheckinClasses, c => c.Code == "VIP");

        Assert.DoesNotContain(data.With(ReferenceEntities.CheckinClass, "deleted", "BUSINESS", null).CheckinClasses, c => c.Code == "BUSINESS");
    }

    [Fact]
    public void The_class_code_of_each_counter_row_is_mapped_by_position()
    {
        var flight = Map("""
            {"id":1,"type":"Departure","countersResources":[
              {"operation":"inserted","resource":{"code":"11","checkinClassCode":"BUSINESS"}},
              {"operation":"inserted","resource":{"code":"12"}},
              {"operation":"inserted","resource":{"code":"13","checkinClassCode":null}},
              {"operation":"inserted","resource":{"code":"14","checkinClassCode":" first "}}]}
            """);

        Assert.Equal(["BUSINESS", null, null, "first"], flight.Resources.Select(r => r.CheckinClassCode));
        Assert.All(flight.Resources, r => Assert.Null(r.CheckinClassDescription));
    }

    [Fact]
    public void Without_a_mapping_for_the_class_the_counters_map_as_before()
    {
        var mapper = FlightFieldMapper.Build(
        [
            FieldMapping.Create(FidsFlightFields.FlightId, null, "id"),
            FieldMapping.Create(FidsFlightFields.FlightType, null, "type"),
            FieldMapping.Create(FidsFlightFields.Counters, null, "countersResources[].resource.code"),
        ]);
        using var doc = JsonDocument.Parse("""{"id":1,"type":"Departure","countersResources":[{"resource":{"code":"11","checkinClassCode":"BUSINESS"}}]}""");

        var counter = Assert.Single(mapper.Map(doc.RootElement, StatusMapper.Build([]))!.Resources);

        Assert.Equal(new FidsResource(ResourceKinds.Counter, "11", null, null), counter);
    }

    [Fact]
    public void The_class_description_comes_from_the_list_by_code_and_ignores_case()
    {
        var flight = Reference().Enrich(Departure(Counter("11", "BUSINESS"), Counter("12", "priority")));

        Assert.Equal([("BUSINESS", "Business"), ("priority", "Priority")], flight.Resources.Select(r => (r.CheckinClassCode!, r.CheckinClassDescription!)));
    }

    [Fact]
    public void A_counter_without_a_class_gets_the_default_class()
    {
        var flight = Reference().Enrich(Departure(Counter("11", null), Counter("12", "BUSINESS")));

        Assert.Equal(("NORMAL", "Normal", true), (flight.Resources[0].CheckinClassCode, flight.Resources[0].CheckinClassDescription, flight.Resources[0].CheckinClassDefaulted));
        Assert.Equal(("BUSINESS", "Business", false), (flight.Resources[1].CheckinClassCode, flight.Resources[1].CheckinClassDescription, flight.Resources[1].CheckinClassDefaulted));
    }

    [Fact]
    public void The_default_follows_the_list_when_the_flight_is_enriched_again_and_a_sent_class_does_not()
    {
        var once = Reference().Enrich(Departure(Counter("11", null), Counter("12", "BUSINESS")));
        var other = Reference([new("BUSINESS", "Business", true, 20), new("NORMAL", "Normal", false, 10)]);

        var again = other.Enrich(once);

        Assert.Equal("BUSINESS", again.Resources[0].CheckinClassCode);
        Assert.Equal("BUSINESS", again.Resources[1].CheckinClassCode);
        Assert.False(again.Resources[1].CheckinClassDefaulted);
    }

    [Fact]
    public void Without_a_default_class_a_counter_without_a_code_stays_without_one()
    {
        var flight = Reference([new("BUSINESS", "Business", false, 20)]).Enrich(Departure(Counter("11", null)));

        var counter = Assert.Single(flight.Resources);
        Assert.Null(counter.CheckinClassCode);
        Assert.Null(counter.CheckinClassDescription);
    }

    [Fact]
    public void A_code_that_is_not_in_the_list_is_kept_with_no_description_and_the_board_still_builds()
    {
        var reference = Reference();
        var flight = reference.Enrich(Departure(Counter("11", "GHOST"), Counter("12", "FIRST"), Counter("13", "BUSINESS")));

        Assert.Equal([("GHOST", null), ("FIRST", null), ("BUSINESS", "Business")], flight.Resources.Select(r => (r.CheckinClassCode, r.CheckinClassDescription)));

        var item = (CounterDataSetItem)ResourceDatasetProjector.ProjectOne(flight, ResourceKinds.Counter, "11", (_, _) => true)!;
        Assert.Equal(("GHOST", null), (item.CheckinClassCode, item.CheckinClassDescription));
        Assert.Equal(3, ScreenFlights.From(flight).Resources.Count);
    }

    [Fact]
    public void Enriching_again_gives_the_same_resources_so_nothing_counts_as_changed()
    {
        var reference = Reference();
        var once = reference.Enrich(Departure(Counter("11", null), Counter("12", "GHOST")));

        Assert.Same(once.Resources, reference.Enrich(once).Resources);
    }

    [Fact]
    public void A_flight_without_counters_keeps_its_resources_untouched()
    {
        var gate = new FidsResource(ResourceKinds.Gate, "A1", null, null);
        var flight = Departure(gate);

        Assert.Same(flight.Resources, Reference().Enrich(flight).Resources);
    }

    [Fact]
    public void The_counter_data_set_item_and_the_flight_list_carry_the_class_to_screens()
    {
        var flight = Reference().Enrich(Departure(Counter("11", "BUSINESS"), new FidsResource(ResourceKinds.Gate, "A1", null, null)));

        var item = ResourceDatasetProjector.ProjectOne(flight, ResourceKinds.Counter, "11", (_, _) => true)!;
        var counter = JsonSerializer.SerializeToElement(item, item.GetType(), _web);
        Assert.Equal("BUSINESS", counter.GetProperty("checkinClassCode").GetString());
        Assert.Equal("Business", counter.GetProperty("checkinClassDescription").GetString());

        var listed = JsonSerializer.SerializeToElement(ScreenFlights.From(flight), _web).GetProperty("resources");
        Assert.Equal("Business", listed[0].GetProperty("checkinClassDescription").GetString());
    }

    [Fact]
    public void A_gate_in_the_flight_list_sends_the_same_json_as_before()
    {
        var json = JsonSerializer.Serialize(ScreenFlights.From(Reference().Enrich(Departure(new FidsResource(ResourceKinds.Gate, "A1", null, null)))), new JsonSerializerOptions(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });

        Assert.DoesNotContain("checkinClass", json, StringComparison.Ordinal);
    }

    [Fact]
    public void A_flights_row_reads_the_counter_allocations_and_an_older_row_without_them_still_reads()
    {
        var row = JsonSerializer.Deserialize<MergedFlightRow>(
            """{"departureId":5,"flightCode":"ZA5","flightDate":"2026-12-02","departureCounters":"1-2","departureCounterAllocations":[{"code":"1","checkinClassCode":"BUSINESS"},{"code":"2","checkinClassCode":null}]}""", _web)!;
        Assert.Equal([("1", "BUSINESS"), ("2", null)], row.DepartureCounterAllocations!.Select(a => (a.Code, a.CheckinClassCode)));

        var older = JsonSerializer.Deserialize<MergedFlightRow>("""{"departureId":5,"flightCode":"ZA5","flightDate":"2026-12-02","departureCounters":"1-2"}""", _web)!;
        Assert.Null(older.DepartureCounterAllocations);
    }
}
