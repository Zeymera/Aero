extern alias MigrationsProject;

using System.IO.Compression;
using System.Text.Json;
using Aero.Fids.Application;
using Aero.Fids.Application.Settings;
using Aero.Fids.Domain;
using Aero.Fids.Domain.Boards;
using Aero.Fids.Domain.Flights;
using Aero.Fids.Domain.Settings;
using Aero.Fids.Infrastructure.Persistence;
using Aero.Fids.Web.Boards;
using Aero.Fids.Web.ScreenDesigns;
using Aero.Shared.Application.Tenancy;
using Aero.Shared.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using MigrationsProject::Aero.Fids.Migrations.Seeders;

namespace Aero.Fids.Tests;

// The estimated time limit: the rule (ShownEstimate), the setting, the remarks that follow it, the payload field and the design package.
public class EstimatedTimeLimitTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DateTimeOffset _scheduled = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    // The local text is what the screens show; for these tests the airport is on UTC+0 unless a flight says otherwise.
    private static string Local(DateTimeOffset t, int offsetHours = 0) => t.ToOffset(TimeSpan.FromHours(offsetHours)).ToString("HH:mm");

    private static FidsFlight Flight(
        string type = FlightTypes.Departure, int? estimateMinutes = null, int estimateSeconds = 0, string status = InternalFlightStatuses.Scheduled,
        DateTimeOffset? scheduled = null, int offsetHours = 0, params FidsResource[] resources)
    {
        var s = scheduled ?? _scheduled;
        DateTimeOffset? e = estimateMinutes is null ? null : s.AddMinutes(estimateMinutes.Value).AddSeconds(estimateSeconds);
        return new FidsFlight(
            1, type, [new FidsFlightDesignator("ZA", "1")], DateOnly.FromDateTime(s.UtcDateTime), status, s, Local(s, offsetHours),
            e, e is null ? null : Local(e.Value, offsetHours), null, "ZMB", resources);
    }

    // ---- the rule ----

    [Theory]
    [InlineData(14, 15, false)]
    [InlineData(15, 15, false)] // exactly the limit is not shown
    [InlineData(16, 15, true)]
    [InlineData(-14, 15, false)]
    [InlineData(-15, 15, false)]
    [InlineData(-16, 15, true)] // earlier counts the same
    [InlineData(0, 15, false)] // estimate equal to the schedule
    [InlineData(0, 0, false)]
    [InlineData(1, 0, true)] // limit 0: every difference of a minute counts
    [InlineData(-1, 0, true)]
    [InlineData(1440, 1440, false)]
    [InlineData(1441, 1440, true)]
    public void An_estimate_is_shown_only_when_it_is_more_than_the_limit_away(int differenceMinutes, int limit, bool shown) =>
        Assert.Equal(shown, ShownEstimate.IsShown(_scheduled, _scheduled.AddMinutes(differenceMinutes), limit));

    [Fact]
    public void No_estimate_is_never_shown()
    {
        Assert.False(ShownEstimate.IsShown(_scheduled, null, 0));
        Assert.Null(ShownEstimate.LocalText(Flight(), 0));
    }

    [Theory]
    [InlineData(15, 59, false)] // 10:15:59 is 15 whole minutes after 10:00:00
    [InlineData(16, 0, true)]
    [InlineData(15, -1, false)] // 10:14:59 cut to 10:14
    [InlineData(16, -1, false)] // 10:15:59 cut to 10:15: 15 minutes
    [InlineData(17, -1, true)]
    public void Seconds_are_cut_off_before_the_times_are_compared(int minutes, int seconds, bool shown) =>
        Assert.Equal(shown, ShownEstimate.IsShown(_scheduled, _scheduled.AddMinutes(minutes).AddSeconds(seconds), 15));

    [Fact]
    public void Seconds_of_the_scheduled_time_are_cut_off_too()
    {
        var scheduled = _scheduled.AddSeconds(59); // 10:00:59 counts as 10:00
        Assert.False(ShownEstimate.IsShown(scheduled, _scheduled.AddMinutes(15), 15));
        Assert.True(ShownEstimate.IsShown(scheduled, _scheduled.AddMinutes(16), 15));
    }

    [Fact]
    public void Instants_are_compared_so_the_time_zone_and_midnight_do_not_matter()
    {
        // Scheduled 23:50 local (UTC+3) on 2 December, estimated 00:30 local on 3 December: 40 minutes.
        var scheduled = new DateTimeOffset(2026, 12, 2, 23, 50, 0, TimeSpan.FromHours(3));
        var flight = Flight(estimateMinutes: 40, scheduled: scheduled, offsetHours: 3);

        Assert.Equal(("23:50", "00:30"), (flight.ScheduledTimeLocal, flight.EstimatedTimeLocal));
        Assert.Equal("00:30", ShownEstimate.LocalText(flight, 15));
        Assert.Null(ShownEstimate.LocalText(flight, 40));
        Assert.Equal("00:30", ShownEstimate.LocalText(flight, 39));
    }

    [Fact]
    public void A_different_offset_on_the_same_instant_is_no_difference()
    {
        var estimated = new DateTimeOffset(2026, 12, 2, 13, 0, 0, TimeSpan.FromHours(3)); // 10:00 UTC
        Assert.False(ShownEstimate.IsShown(_scheduled, estimated, 0));
    }

    [Fact]
    public void The_rule_compares_instants_not_the_local_text()
    {
        // A text that reads like the schedule does not hide a real difference, and the other way round.
        var flight = Flight(estimateMinutes: 30) with { EstimatedTimeLocal = "10:00" };
        Assert.Equal("10:00", ShownEstimate.LocalText(flight, 15));
        Assert.Null(ShownEstimate.LocalText(Flight(estimateMinutes: 5) with { EstimatedTimeLocal = "11:00" }, 15));
    }

    [Fact]
    public void A_limit_changed_at_run_time_applies_to_the_next_payload()
    {
        var flight = Flight(estimateMinutes: 20);
        var limits = new TenantEstimatedTimeLimit();

        Assert.Equal(EstimatedTimeLimit.DefaultMinutes, limits.Get("LTBA"));
        Assert.Equal("10:20", ScreenFlights.From(flight, limits.Get("LTBA")).ShownEstimatedTimeLocal);

        limits.Set("LTBA", 30);
        Assert.Null(ScreenFlights.From(flight, limits.Get("LTBA")).ShownEstimatedTimeLocal);
        Assert.Null(FlightRemarks.ForList(flight, limits.Get("LTBA")));

        limits.Set("LTBA", 0);
        Assert.Equal("10:20", ScreenFlights.From(flight, limits.Get("LTBA")).ShownEstimatedTimeLocal);
        Assert.Equal(EstimatedTimeLimit.DefaultMinutes, limits.Get("OTHER")); // another airport keeps its own value
    }

    // ---- remarks ----

    [Fact]
    public void An_arrival_says_expected_with_the_shown_estimate_earlier_or_later_and_nothing_inside_the_limit()
    {
        Assert.Equal(new FlightRemark(RemarkCodes.Expected, RemarkTone.Info, "10:30"), FlightRemarks.ForList(Flight(FlightTypes.Arrival, 30)));
        Assert.Equal(new FlightRemark(RemarkCodes.Expected, RemarkTone.Info, "09:30"), FlightRemarks.ForList(Flight(FlightTypes.Arrival, -30)));
        Assert.Null(FlightRemarks.ForList(Flight(FlightTypes.Arrival, 15)));
        Assert.Null(FlightRemarks.ForList(Flight(FlightTypes.Arrival, -10)));
        Assert.Null(FlightRemarks.ForList(Flight(FlightTypes.Arrival)));
    }

    [Fact]
    public void A_departure_and_a_gate_say_delayed_only_for_a_shown_later_estimate()
    {
        var later = new FlightRemark(RemarkCodes.Delayed, RemarkTone.Alert, "10:30");
        Assert.Equal(later, FlightRemarks.ForList(Flight(estimateMinutes: 30)));
        Assert.Equal(later, FlightRemarks.ForGate(Flight(estimateMinutes: 30), null));

        // Earlier: in the Estimated column but not a delay.
        Assert.Null(FlightRemarks.ForList(Flight(estimateMinutes: -30)));
        Assert.Equal(RemarkCodes.Scheduled, FlightRemarks.ForGate(Flight(estimateMinutes: -30), null).Code);
        Assert.Equal(RemarkCodes.GateOpen, FlightRemarks.ForGate(Flight(estimateMinutes: -30), InternalResourceStatuses.Open).Code);

        // Inside the limit: no remark.
        Assert.Null(FlightRemarks.ForList(Flight(estimateMinutes: 15)));
        Assert.Equal(RemarkCodes.Scheduled, FlightRemarks.ForGate(Flight(estimateMinutes: 10), null).Code);
    }

    [Fact]
    public void A_belt_names_the_shown_estimate_or_else_the_scheduled_time()
    {
        Assert.Equal(new FlightRemark(RemarkCodes.Expected, RemarkTone.Warn, "10:30"), FlightRemarks.ForBelt(Flight(FlightTypes.Arrival, 30), null));
        Assert.Equal(new FlightRemark(RemarkCodes.Expected, RemarkTone.Info, "09:30"), FlightRemarks.ForBelt(Flight(FlightTypes.Arrival, -30), null));
        Assert.Equal(new FlightRemark(RemarkCodes.Expected, RemarkTone.Info, "10:00"), FlightRemarks.ForBelt(Flight(FlightTypes.Arrival, 10), null));
        Assert.Equal(new FlightRemark(RemarkCodes.Expected, RemarkTone.Info, "10:00"), FlightRemarks.ForBelt(Flight(FlightTypes.Arrival), null));
    }

    [Fact]
    public void The_other_remarks_do_not_change()
    {
        var late = Flight(FlightTypes.Arrival, 30, status: InternalFlightStatuses.Cancelled);
        Assert.Equal(RemarkCodes.Cancelled, FlightRemarks.ForList(late)!.Code);
        Assert.Equal(RemarkCodes.Cancelled, FlightRemarks.ForBelt(late, null).Code);
        Assert.Equal(RemarkCodes.Boarding, FlightRemarks.ForList(Flight(estimateMinutes: 30, status: InternalFlightStatuses.Boarding))!.Code);
        Assert.Equal(RemarkCodes.Departed, FlightRemarks.ForList(Flight(estimateMinutes: 30, status: InternalFlightStatuses.Departed))!.Code);
        Assert.Equal(RemarkCodes.Landed, FlightRemarks.ForList(Flight(FlightTypes.Arrival, 30, status: InternalFlightStatuses.Landed))!.Code);
    }

    public static TheoryData<int?, int> Estimates() => new()
    {
        { null, 15 }, { 0, 15 }, { 10, 15 }, { 15, 15 }, { 16, 15 }, { 30, 15 }, { -10, 15 }, { -16, 15 }, { -60, 15 }, { 1, 0 }, { 5, 30 }, { 45, 30 },
    };

    [Theory]
    [MemberData(nameof(Estimates))]
    public void No_remark_names_a_time_that_differs_from_the_estimated_column(int? minutes, int limit)
    {
        foreach (var type in new[] { FlightTypes.Arrival, FlightTypes.Departure })
        {
            var flight = Flight(type, minutes);
            var shown = ShownEstimate.LocalText(flight, limit);
            var remarks = new[] { FlightRemarks.ForList(flight, limit), FlightRemarks.ForGate(flight, null, limit), FlightRemarks.ForBelt(flight, null, limit) };

            foreach (var remark in remarks.Where(r => r is { Code: RemarkCodes.Delayed or RemarkCodes.Expected }))
            {
                // Delayed and Expected carry the Estimated column's time; only the belt may fall back to the scheduled time when the column is empty.
                Assert.True(remark!.Time == shown || (shown is null && remark.Time == flight.ScheduledTimeLocal && remark == remarks[2]), $"{type} {minutes} {limit}: {remark}");
            }
        }
    }

    // ---- the payload ----

    private static readonly JsonSerializerOptions _sent = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    [Fact]
    public void The_list_item_has_the_new_field_only_when_shown_and_keeps_the_old_fields()
    {
        var shown = JsonSerializer.SerializeToElement(ScreenFlights.From(Flight(estimateMinutes: 25)), _sent);
        Assert.Equal("10:25", shown.GetProperty("shownEstimatedTimeLocal").GetString());
        Assert.Equal("10:25", shown.GetProperty("estimatedTimeLocal").GetString());
        Assert.Equal("10:00", shown.GetProperty("scheduledTimeLocal").GetString());
        Assert.True(shown.TryGetProperty("estimatedTime", out _));

        foreach (var flight in new[] { Flight(estimateMinutes: 10), Flight(estimateMinutes: 15), Flight() })
        {
            var inside = JsonSerializer.SerializeToElement(ScreenFlights.From(flight), _sent);
            Assert.False(inside.TryGetProperty("shownEstimatedTimeLocal", out _));
            Assert.Equal(flight.EstimatedTimeLocal, inside.TryGetProperty("estimatedTimeLocal", out var local) ? local.GetString() : null);
        }
    }

    [Fact]
    public void Counter_gate_belt_and_spot_items_and_the_overview_carry_the_field()
    {
        var resources = new[]
        {
            new FidsResource(ResourceKinds.Counter, "11", InternalResourceStatuses.Open, null),
            new FidsResource(ResourceKinds.Gate, "G1", InternalResourceStatuses.Open, null),
            new FidsResource(ResourceKinds.Belt, "B1", InternalResourceStatuses.Open, null),
            new FidsResource(ResourceKinds.Spot, "S1", null, null),
        };
        var far = Flight(estimateMinutes: 25, resources: resources);
        var near = Flight(estimateMinutes: 5, resources: resources);

        foreach (var (kind, code) in new[] { (ResourceKinds.Counter, "11"), (ResourceKinds.Gate, "G1"), (ResourceKinds.Belt, "B1"), (ResourceKinds.Spot, "S1") })
        {
            var item = ResourceDatasetProjector.ProjectOne(far, kind, code, (_, _) => true)!;
            var json = JsonSerializer.SerializeToElement(item, item.GetType(), _sent);
            Assert.Equal("10:25", json.GetProperty("shownEstimatedTimeLocal").GetString());
            Assert.Equal("10:25", json.GetProperty("estimatedTimeLocal").GetString());

            var inside = ResourceDatasetProjector.ProjectOne(near, kind, code, (_, _) => true)!;
            Assert.False(JsonSerializer.SerializeToElement(inside, inside.GetType(), _sent).TryGetProperty("shownEstimatedTimeLocal", out _));

            // The limit passed in is the one used.
            var wide = ResourceDatasetProjector.ProjectOne(far, kind, code, (_, _) => true, null, 30)!;
            Assert.False(JsonSerializer.SerializeToElement(wide, wide.GetType(), _sent).TryGetProperty("shownEstimatedTimeLocal", out _));
        }

        var overview = ResourceDatasetProjector.ProjectOverview(ResourceKinds.Gate, [far, near], (_, _) => true);
        Assert.Equal(["10:25", null], overview.Single().Flights.Select(f => f.ShownEstimatedTimeLocal));
    }

    [Fact]
    public void The_gate_and_belt_remarks_of_the_items_follow_the_limit()
    {
        var gate = new FidsResource(ResourceKinds.Gate, "G1", null, null);
        var late = Flight(estimateMinutes: 20, resources: gate);
        Assert.Equal(RemarkCodes.Delayed, ((GateDataSetItem)ResourceDatasetProjector.ProjectOne(late, ResourceKinds.Gate, "G1", (_, _) => true)!).Remark!.Code);
        Assert.Equal(RemarkCodes.Scheduled, ((GateDataSetItem)ResourceDatasetProjector.ProjectOne(late, ResourceKinds.Gate, "G1", (_, _) => true, null, 20)!).Remark!.Code);
    }

    // ---- the setting ----

    [Theory]
    [InlineData(null, 15)]
    [InlineData("", 15)]
    [InlineData("abc", 15)]
    [InlineData("-1", 15)]
    [InlineData("1.5", 15)]
    [InlineData("1441", 15)]
    [InlineData("0", 0)]
    [InlineData("30", 30)]
    [InlineData("1440", 1440)]
    public void The_saved_text_is_parsed_and_anything_else_is_the_default(string? saved, int expected) =>
        Assert.Equal(expected, EstimatedTimeLimit.Parse(saved));

    [Fact]
    public void The_range_is_zero_to_a_day()
    {
        Assert.True(EstimatedTimeLimit.IsValid(0));
        Assert.True(EstimatedTimeLimit.IsValid(1440));
        Assert.False(EstimatedTimeLimit.IsValid(-1));
        Assert.False(EstimatedTimeLimit.IsValid(1441));
        Assert.Equal(15, EstimatedTimeLimit.DefaultMinutes);
    }

    private static async Task<(SettingsService Service, TenantEstimatedTimeLimit Limits, InMemoryFidsFactory Factory)> CreateServiceAsync()
    {
        var store = new FakeFidsTenantStore();
        var tenant = new TenantContext(store);
        tenant.Set((await store.FindAsync(FakeFidsTenantStore.TenantId, Ct))!);
        var factory = new InMemoryFidsFactory();
        var limits = new TenantEstimatedTimeLimit();
        var service = new SettingsService(factory.Create(InMemoryFidsFactory.ConnectionString), new TenantTimeZones(), tenant,
            new Aero.Fids.Application.Languages.ScreenLanguageRegistry(factory, store), null, null, limits);
        return (service, limits, factory);
    }

    [Fact]
    public async Task The_service_saves_validates_and_publishes_the_limit()
    {
        var (service, limits, _) = await CreateServiceAsync();

        Assert.Equal(15, await service.GetEstimatedTimeLimitAsync(Ct));

        await service.SetEstimatedTimeLimitAsync(25, Ct);
        Assert.Equal(25, await service.GetEstimatedTimeLimitAsync(Ct));
        Assert.Equal(25, limits.Get(FakeFidsTenantStore.TenantId));

        await Assert.ThrowsAsync<FidsValidationException>(() => service.SetEstimatedTimeLimitAsync(-1, Ct));
        await Assert.ThrowsAsync<FidsValidationException>(() => service.SetEstimatedTimeLimitAsync(1441, Ct));
        Assert.Equal(25, await service.GetEstimatedTimeLimitAsync(Ct));
        Assert.Equal(25, limits.Get(FakeFidsTenantStore.TenantId));

        await service.SetEstimatedTimeLimitAsync(0, Ct);
        Assert.Equal(0, await service.GetEstimatedTimeLimitAsync(Ct));
        Assert.Equal(0, limits.Get(FakeFidsTenantStore.TenantId));
    }

    [Fact]
    public async Task The_loader_reads_the_limit_with_the_time_zone()
    {
        var factory = new InMemoryFidsFactory();
        await using (var db = factory.Create(InMemoryFidsFactory.ConnectionString))
        {
            db.FidsSettingSet.Add(FidsSetting.Create(FidsSettingKeys.EstimatedTimeLimitMinutes, "40"));
            await db.SaveChangesAsync(Ct);
        }

        var limits = new TenantEstimatedTimeLimit();
        await new TenantTimeZoneLoader(factory, new FakeFidsTenantStore(), new TenantTimeZones(), null, null, limits)
            .LoadAsync(FakeFidsTenantStore.TenantId, Ct);

        Assert.Equal(40, limits.Get(FakeFidsTenantStore.TenantId));
    }

    [Fact]
    public async Task The_seeder_adds_the_row_only_when_it_is_missing()
    {
        var store = new FakeFidsTenantStore();
        var tenant = new TenantContext(store);
        tenant.Set((await store.FindAsync(FakeFidsTenantStore.TenantId, Ct))!);
        var factory = new InMemoryFidsFactory();
        using var db = (FidsDbContext)factory.Create(InMemoryFidsFactory.ConnectionString);
        var seeder = new FidsSettingSeeder(db, tenant, NullLogger<FidsSettingSeeder>.Instance);

        await seeder.SeedAsync(Ct);
        Assert.Equal("15", (await db.FidsSettingSet.SingleAsync(s => s.Key == FidsSettingKeys.EstimatedTimeLimitMinutes, Ct)).Value);

        // An admin's value stays through the next run.
        (await db.FidsSettingSet.SingleAsync(s => s.Key == FidsSettingKeys.EstimatedTimeLimitMinutes, Ct)).UpdateValue("45");
        await db.SaveChangesAsync(Ct);
        await seeder.SeedAsync(Ct);
        Assert.Equal("45", (await db.FidsSettingSet.SingleAsync(s => s.Key == FidsSettingKeys.EstimatedTimeLimitMinutes, Ct)).Value);
        Assert.Equal(1, await db.FidsSettingSet.CountAsync(s => s.Key == FidsSettingKeys.EstimatedTimeLimitMinutes, Ct));
    }

    // ---- screen texts ----

    [Fact]
    public void The_column_texts_exist_in_the_catalog_and_the_built_in_languages_and_the_old_one_stays()
    {
        Assert.Equal("Time", ScreenTexts.All.Single(t => t.Key == "COL_TIME").Default);
        Assert.Equal("Scheduled", ScreenTexts.All.Single(t => t.Key == "COL_SCHEDULED").Default);
        Assert.Equal("Estimated", ScreenTexts.All.Single(t => t.Key == "COL_ESTIMATED").Default);

        var tr = BuiltInLanguages.All.Single(l => l.Code == "tr").Texts;
        Assert.Equal(("Planlanan", "Tahmini"), (tr["COL_SCHEDULED"], tr["COL_ESTIMATED"]));
        var ar = BuiltInLanguages.All.Single(l => l.Code == "ar").Texts;
        Assert.False(string.IsNullOrWhiteSpace(ar["COL_SCHEDULED"]));
        Assert.False(string.IsNullOrWhiteSpace(ar["COL_ESTIMATED"]));
    }

    // ---- the download ----

    private static Dictionary<string, byte[]> Download(string screenType)
    {
        var web = Path.Combine(RepositoryRoot.Path, "src/Fids/Aero.Fids.Web");
        var designs = new FileBaseScreenDesigns(Path.Combine(web, "BaseScreenDesigns"));
        var kit = new ScreenDesignKit(Path.Combine(web, "ScreenDesignKit"), new PhysicalFileProvider(Path.Combine(web, "wwwroot")));
        var key = designs.ForScreenType(screenType)!.Key;

        using var zip = new ZipArchive(new MemoryStream(kit.Zip(designs.GetFiles(key), screenType)));
        return zip.Entries.Where(e => e.Length > 0).ToDictionary(e => e.FullName, e =>
        {
            using var stream = e.Open();
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return buffer.ToArray();
        });
    }

    private static string Text(Dictionary<string, byte[]> files, string path) => System.Text.Encoding.UTF8.GetString(files[path]);

    [Theory]
    [InlineData(DisplayClientTypes.DepartureFlightList, "departures.json")]
    [InlineData(DisplayClientTypes.ArrivalFlightList, "arrivals.json")]
    [InlineData(DisplayClientTypes.Counter, "counter.json")]
    [InlineData(DisplayClientTypes.Gate, "gate.json")]
    [InlineData(DisplayClientTypes.ArrivalBelt, "belt.json")]
    public void The_download_has_the_changed_script_readme_and_sample_data(string screenType, string sample)
    {
        var files = Download(screenType);

        var script = Text(files, "fids-screen.js");
        Assert.Contains("shownEstimatedTimeLocal", script);
        Assert.Contains("COL_ESTIMATED", script);
        Assert.Contains("COL_SCHEDULED", script);
        Assert.DoesNotContain("isLate", script); // the client no longer repeats the server's rule
        Assert.Contains("c-est", Text(files, "fids-screen.css"));
        Assert.Contains("shownEstimatedTimeLocal", Text(files, "README.md"));
        Assert.Contains("### Estimated time column", Text(files, "README.md"));

        using var data = JsonDocument.Parse(files["sample-data/" + sample]);
        foreach (var item in data.RootElement.GetProperty("items").EnumerateArray())
        {
            // The field is in the sample exactly where the rule says so, for the default limit.
            var scheduled = item.GetProperty("scheduledTime").GetDateTimeOffset();
            DateTimeOffset? estimated = item.TryGetProperty("estimatedTime", out var e) ? e.GetDateTimeOffset() : null;
            var expected = ShownEstimate.IsShown(scheduled, estimated, EstimatedTimeLimit.DefaultMinutes);
            Assert.Equal(expected, item.TryGetProperty("shownEstimatedTimeLocal", out var shown));
            if (expected)
                Assert.Equal(item.GetProperty("estimatedTimeLocal").GetString(), shown.GetString());
        }
    }

    [Fact]
    public void The_sample_lists_show_a_later_and_an_earlier_estimate_one_inside_the_limit_and_one_without()
    {
        using var data = JsonDocument.Parse(Text(Download(DisplayClientTypes.DepartureFlightList), "sample-data/departures.json"));
        var kinds = data.RootElement.GetProperty("items").EnumerateArray().Select(i =>
        {
            if (!i.TryGetProperty("estimatedTime", out var e)) return "none";
            var minutes = (e.GetDateTimeOffset() - i.GetProperty("scheduledTime").GetDateTimeOffset()).TotalMinutes;
            return i.TryGetProperty("shownEstimatedTimeLocal", out _) ? (minutes > 0 ? "later" : "earlier") : "inside";
        }).ToList();

        Assert.Contains("later", kinds);
        Assert.Contains("earlier", kinds);
        Assert.Contains("inside", kinds);
        Assert.Contains("none", kinds);
    }
}
