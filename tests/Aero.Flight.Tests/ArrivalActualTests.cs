using System.Text.Json;
using Aero.Flight.Application.OpsFlights.Commands;
using Aero.Flight.Application.OpsFlights.Csv;
using Aero.Flight.Application.OpsFlights.Queries;
using Aero.Flight.Contracts.Inbound;
using Aero.Shared.Application.Managers;
using static Aero.Flight.Tests.FlightServices;

namespace Aero.Flight.Tests;

public class ArrivalActualTests
{
    private static readonly DateTimeOffset _sta = new(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class NoConfig : IAeroConfigManager
    {
        public Task<string?> GetAsync(string configurationName, CancellationToken ct) => Task.FromResult<string?>(null);
        public Task<int> GetIntAsync(string configurationName, int fallback, CancellationToken ct) => Task.FromResult(fallback);
        public Task<IReadOnlyDictionary<string, string>> GetByPrefixAsync(string prefix, CancellationToken ct) => Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());
        public Task SetAsync(string configurationName, string value, CancellationToken ct) => Task.CompletedTask;
    }

    [Fact]
    public async Task The_detail_shows_the_calculated_arrival_actual_and_follows_the_times()
    {
        await using var db = await ContextAsync(nameof(The_detail_shows_the_calculated_arrival_actual_and_follows_the_times));
        var (_, flight) = await Creation(db).CreateArrivalAsync(new ArrivalFlightCreationInput("TK", "100", _sta, "LHR"), Ct);
        var handler = new GetArrivalFlightDetailQueryHandler(db);

        Assert.Equal(_sta, (await handler.HandleAsync(new GetArrivalFlightDetailQuery(flight!.Id), Ct))!.ActualArrival);

        flight.UpdateEta(_sta.AddMinutes(5));
        await db.SaveChangesAsync(Ct);
        Assert.Equal(_sta.AddMinutes(5), (await handler.HandleAsync(new GetArrivalFlightDetailQuery(flight.Id), Ct))!.ActualArrival);

        flight.RecordTouchDown(_sta.AddMinutes(8));
        await db.SaveChangesAsync(Ct);
        Assert.Equal(_sta.AddMinutes(8), (await handler.HandleAsync(new GetArrivalFlightDetailQuery(flight.Id), Ct))!.ActualArrival);

        flight.RecordOnBlock(_sta.AddMinutes(15));
        await db.SaveChangesAsync(Ct);
        Assert.Equal(_sta.AddMinutes(15), (await handler.HandleAsync(new GetArrivalFlightDetailQuery(flight.Id), Ct))!.ActualArrival);
    }

    [Fact]
    public async Task The_export_uses_the_arrival_actual_and_the_departure_actual()
    {
        await using var db = await ContextAsync(nameof(The_export_uses_the_arrival_actual_and_the_departure_actual));
        var (_, arrival) = await Creation(db).CreateArrivalAsync(new ArrivalFlightCreationInput("TK", "100", _sta, "LHR"), Ct);
        arrival!.RecordTouchDown(_sta.AddMinutes(8));
        var (_, departure) = await Creation(db).CreateDepartureAsync(new DepartureFlightCreationInput("TK", "101", _sta.AddHours(1), "LHR"), Ct);
        departure!.RecordOffBlock(_sta.AddMinutes(70));
        await db.SaveChangesAsync(Ct);

        var export = await new GetFlightExportQueryHandler(db, new NoConfig(), new FixedClock(_sta))
            .HandleAsync(new GetFlightExportQuery(new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 10)), Ct);

        Assert.Equal(_sta.AddMinutes(8), export.Rows.Single(r => r.Direction == "A").Actual);
        Assert.Equal(_sta.AddMinutes(70), export.Rows.Single(r => r.Direction == "D").Actual);
    }

    [Fact]
    public async Task A_linked_departure_cannot_have_a_departure_time_before_the_arrival_touchdown_or_on_block()
    {
        await using var db = await ContextAsync(nameof(A_linked_departure_cannot_have_a_departure_time_before_the_arrival_touchdown_or_on_block));
        var (_, arrival) = await Creation(db).CreateArrivalAsync(new ArrivalFlightCreationInput("TK", "100", _sta, "LHR"), Ct);
        var (_, departure) = await Creation(db).CreateDepartureAsync(new DepartureFlightCreationInput("TK", "101", _sta.AddHours(1), "LHR"), Ct);
        arrival!.RecordTouchDown(_sta.AddMinutes(30));
        arrival.RecordOnBlock(_sta.AddMinutes(40));
        departure!.RecordOffBlock(_sta.AddMinutes(10));
        departure.RecordTakeOff(_sta.AddMinutes(35));
        await db.SaveChangesAsync(Ct);

        Assert.Equal(LinkFlightsResult.DepartureNotAfterArrival, await new LinkFlightsCommandHandler(db).HandleAsync(new LinkFlightsCommand(arrival.Id, departure.Id), Ct));
    }

    [Fact]
    public async Task An_eta_only_arrival_never_blocks_the_linked_departure()
    {
        await using var db = await ContextAsync(nameof(An_eta_only_arrival_never_blocks_the_linked_departure));
        var (_, arrival) = await Creation(db).CreateArrivalAsync(new ArrivalFlightCreationInput("TK", "100", _sta, "LHR"), Ct);
        var (_, departure) = await Creation(db).CreateDepartureAsync(new DepartureFlightCreationInput("TK", "101", _sta.AddHours(1), "LHR"), Ct);
        arrival!.UpdateEta(_sta.AddHours(3));
        await db.SaveChangesAsync(Ct);

        Assert.Equal(LinkFlightsResult.Success, await new LinkFlightsCommandHandler(db).HandleAsync(new LinkFlightsCommand(arrival.Id, departure!.Id), Ct));
    }

    [Fact]
    public async Task An_inbound_touchdown_is_applied_and_an_ata_in_the_json_is_ignored()
    {
        await using var db = await ContextAsync(nameof(An_inbound_touchdown_is_applied_and_an_ata_in_the_json_is_ignored));
        var (_, flight) = await Creation(db).CreateArrivalAsync(new ArrivalFlightCreationInput("TK", "100", _sta, "LHR"), Ct);
        var json = $$"""{"flightNumber":"TK 100","sta":"{{_sta:O}}","ata":"{{_sta.AddMinutes(1):O}}","touchDown":"{{_sta.AddMinutes(7):O}}"}""";
        var message = JsonSerializer.Deserialize<ArrivalFlightUpdated>(json, JsonSerializerOptions.Web)!;

        await Update(db).PatchArrivalAsync(flight!, message, Ct);

        Assert.Equal(_sta.AddMinutes(7), flight!.TouchDown);
    }

    [Fact]
    public async Task An_inbound_take_off_is_applied_and_an_atd_in_the_json_is_ignored()
    {
        await using var db = await ContextAsync(nameof(An_inbound_take_off_is_applied_and_an_atd_in_the_json_is_ignored));
        var (_, flight) = await Creation(db).CreateDepartureAsync(new DepartureFlightCreationInput("TK", "101", _sta, "LHR"), Ct);
        var json = $$"""{"flightNumber":"TK 101","std":"{{_sta:O}}","atd":"{{_sta.AddMinutes(1):O}}","takeOff":"{{_sta.AddMinutes(12):O}}"}""";
        var message = JsonSerializer.Deserialize<DepartureFlightUpdated>(json, JsonSerializerOptions.Web)!;

        await Update(db).PatchDepartureAsync(flight!, message, Ct);

        Assert.Equal(_sta.AddMinutes(12), flight!.TakeOff);
    }
}
