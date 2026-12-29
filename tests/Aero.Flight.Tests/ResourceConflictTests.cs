using Aero.Flight.Application.OpsFlights.Resources;
using Aero.Flight.Application.Resources;
using Aero.Flight.Contracts.Requests.Flights;
using Aero.Flight.Domain.Metadatas;
using Aero.Flight.Domain.Ops;
using Aero.Flight.Domain.Ops.Resources;
using Aero.Flight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aero.Flight.Tests;

public class ResourceConflictTests
{
    private static readonly DateTimeOffset _t = new(2026, 12, 29, 11, 25, 0, TimeSpan.Zero);

    private static async Task<AeroFlightDbContext> NewContextAsync(string name)
    {
        var context = new AeroFlightDbContext(new DbContextOptionsBuilder<AeroFlightDbContext>().UseInMemoryDatabase(name).Options);
        await context.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
        return context;
    }

    private static async Task<ArrivalFlight> ArrivalWithGateAsync(AeroFlightDbContext context, string number, string gate, DateTimeOffset begin, DateTimeOffset end)
    {
        var flight = ArrivalFlight.Create("TK", number, begin, "IST", "D");
        context.Add(flight);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        flight.AddGate(gate).SetPlan(begin, end);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return flight;
    }

    [Fact]
    public void Touching_intervals_do_not_overlap_and_a_real_overlap_returns_the_shared_window()
    {
        Assert.Null(ResourceOverlap.Window(_t, _t.AddMinutes(60), _t.AddMinutes(60), _t.AddMinutes(120)));
        Assert.Equal((_t.AddMinutes(40), _t.AddMinutes(60)), ResourceOverlap.Window(_t, _t.AddMinutes(60), _t.AddMinutes(40), _t.AddMinutes(100)));
    }

    [Fact]
    public async Task Assigning_an_overlapping_gate_succeeds_and_warns_with_the_other_flight_and_window()
    {
        await using var context = await NewContextAsync(nameof(Assigning_an_overlapping_gate_succeeds_and_warns_with_the_other_flight_and_window));
        await ArrivalWithGateAsync(context, "TK 001", "A02", _t, _t.AddMinutes(60));
        var second = ArrivalFlight.Create("TK", "TK 002", _t.AddMinutes(40), "IST", "D");
        context.Add(second);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var service = new FlightResourceService<OpsArrivalGate>(context, new ArrivalGateResourceFactory(), new NoStatusResolver());
        var handler = new AddFlightResourceCommandHandler<OpsArrivalGate>(service, new ResourceConflictFinder(context));
        var response = await handler.HandleAsync(
            new AddFlightResourceCommand<OpsArrivalGate>(second.Id, new FlightResourceRequest("A02", _t.AddMinutes(40), _t.AddMinutes(100), null)),
            CancellationToken.None);

        Assert.Equal("A02", response.Code);
        var warning = Assert.Single(response.Warnings!);
        Assert.Equal("TK 001", warning.FlightDisplay);
        Assert.Equal((_t.AddMinutes(40), _t.AddMinutes(60)), (warning.Start, warning.End));
    }

    [Fact]
    public async Task Touching_cancelled_and_other_code_rows_give_no_warning()
    {
        await using var context = await NewContextAsync(nameof(Touching_cancelled_and_other_code_rows_give_no_warning));
        var first = await ArrivalWithGateAsync(context, "TK 001", "A02", _t, _t.AddMinutes(60));
        var cancelled = await ArrivalWithGateAsync(context, "TK 003", "A02", _t, _t.AddMinutes(60));
        cancelled.Cancel(_t);
        await ArrivalWithGateAsync(context, "TK 004", "A03", _t, _t.AddMinutes(60));
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        var finder = new ResourceConflictFinder(context);

        var touching = await ArrivalWithGateAsync(context, "TK 002", "A02", _t.AddMinutes(60), _t.AddMinutes(120));
        Assert.Empty(await finder.FindAsync(touching.OpsGates.Single(), CancellationToken.None));

        Assert.Empty(await finder.FindAsync(first.OpsGates.Single(), CancellationToken.None));
    }

    [Fact]
    public async Task A_departure_gate_overlapping_an_arrival_gate_on_the_same_code_warns()
    {
        await using var context = await NewContextAsync(nameof(A_departure_gate_overlapping_an_arrival_gate_on_the_same_code_warns));
        await ArrivalWithGateAsync(context, "TK 001", "A02", _t, _t.AddMinutes(60));
        var departure = DepartureFlight.Create("TK", "TK 900", _t.AddMinutes(30), "LHR", "D");
        context.Add(departure);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        var gate = departure.AddGate("A02");
        gate.SetPlan(_t.AddMinutes(30), _t.AddMinutes(90));
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var warnings = await new ResourceConflictFinder(context).FindAsync(gate, CancellationToken.None);

        Assert.Equal("TK 001", Assert.Single(warnings).FlightDisplay);
    }

    [Fact]
    public async Task The_gantt_marks_both_overlapping_bars_with_each_others_flight_and_leaves_touching_bars_alone()
    {
        await using var context = await NewContextAsync(nameof(The_gantt_marks_both_overlapping_bars_with_each_others_flight_and_leaves_touching_bars_alone));
        await ArrivalWithGateAsync(context, "TK 001", "A02", _t, _t.AddMinutes(60));
        await ArrivalWithGateAsync(context, "TK 002", "A02", _t.AddMinutes(40), _t.AddMinutes(100));
        await ArrivalWithGateAsync(context, "TK 005", "A02", _t.AddMinutes(100), _t.AddMinutes(160));
        var day = DateOnly.FromDateTime(_t.UtcDateTime);

        var bars = await new GetGanttItemsQueryHandler(context, new GanttResourceColorTests.NoConfig())
            .HandleAsync(new GetGanttItemsQuery("Gate", day, day), CancellationToken.None);

        var byFlight = bars.ToDictionary(b => b.FlightDisplay);
        Assert.Equal("TK 002", Assert.Single(byFlight["TK 001"].Conflicts!).FlightDisplay);
        Assert.Equal("TK 001", Assert.Single(byFlight["TK 002"].Conflicts!).FlightDisplay);
        Assert.Null(byFlight["TK 005"].Conflicts);
    }

    private sealed class NoStatusResolver : IResourceDefaultStatusResolver
    {
        public Task<string?> ResolveDefaultStatusCodeAsync<T>(CancellationToken ct) where T : ResourceBase => Task.FromResult<string?>(null);
        public Task<string?> ResolveCloseStatusCodeAsync<T>(CancellationToken ct) where T : ResourceBase => Task.FromResult<string?>(null);
        public Task<IResourceStatus?> FindByCodeAsync<T>(string code, CancellationToken ct) where T : ResourceBase => Task.FromResult<IResourceStatus?>(null);
        public Task EnsureDefaultStatusAsync<T>(T resource, CancellationToken ct) where T : ResourceBase => Task.CompletedTask;
    }
}
