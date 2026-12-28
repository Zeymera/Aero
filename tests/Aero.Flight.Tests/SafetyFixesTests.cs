using Aero.Flight.Application.OpsFlights;
using Aero.Flight.Application.OpsFlights.Commands;
using Aero.Flight.Application.OpsFlights.Resources;
using Aero.Flight.Application.Resources;
using Aero.Flight.Contracts.Inbound;
using Aero.Flight.Domain.Metadatas;
using Aero.Flight.Domain.Ops;
using Aero.Flight.Domain.Ops.Resources;
using Aero.Flight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aero.Flight.Tests;

public class SafetyFixesTests
{
    private static readonly DateTimeOffset _noon = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    private const string _closed = "CLOSED";

    private sealed class CloseCode : IResourceDefaultStatusResolver
    {
        public Task<string?> ResolveDefaultStatusCodeAsync<TResource>(CancellationToken ct) where TResource : ResourceBase => Task.FromResult<string?>("OPEN");
        public Task<string?> ResolveCloseStatusCodeAsync<TResource>(CancellationToken ct) where TResource : ResourceBase => Task.FromResult<string?>(_closed);
        public Task<IResourceStatus?> FindByCodeAsync<TResource>(string code, CancellationToken ct) where TResource : ResourceBase => Task.FromResult<IResourceStatus?>(null);
        public Task EnsureDefaultStatusAsync<TResource>(TResource resource, CancellationToken ct) where TResource : ResourceBase => Task.CompletedTask;
    }

    private static FlightUpdateService Service(AeroFlightDbContext context) => new(
        context, FlightServices.Rules, new FlightCountryTypeResolver(context), new FlightAutoLinker(context),
        new ResourceAutoCloseService(context, new GanttResourceColorTests.NoConfig(), new CloseCode(), TimeProvider.System));

    private static async Task<DepartureFlight> DepartureWithResourcesAsync(AeroFlightDbContext context)
    {
        var flight = DepartureFlight.Create("TK", "TK300", _noon, "LHR", "I");
        context.Add(flight);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        foreach (var r in new ResourceBase[] { flight.AddGate("G1"), flight.AddBelt("B1"), flight.AddCounter("C1") })
        {
            r.SetPlan(_noon.AddHours(-2), _noon);
            r.UpdateStatus("OPEN");
        }

        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return flight;
    }

    [Fact]
    public async Task An_inbound_CNL_sets_the_cancellation_time_and_releases_gate_belt_and_counter()
    {
        await using var context = await FlightServices.ContextAsync(nameof(An_inbound_CNL_sets_the_cancellation_time_and_releases_gate_belt_and_counter));
        var flight = await DepartureWithResourcesAsync(context);

        await Service(context).PatchDepartureAsync(flight, new DepartureFlightUpdated("TK300", _noon, FlightStatusCode: "CNL"), CancellationToken.None);

        var saved = await context.Set<DepartureFlight>().SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(FlightStatusCodes.Cancelled, saved.Status);
        Assert.NotNull(saved.CancellationDateTime);
        Assert.All(await context.Set<OpsDepartureGate>().ToListAsync(TestContext.Current.CancellationToken), r => Assert.Equal(_closed, r.StatusCode));
        Assert.All(await context.Set<OpsDepartureBelt>().ToListAsync(TestContext.Current.CancellationToken), r => Assert.Equal(_closed, r.StatusCode));
        var counter = await context.Set<OpsCounter>().SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(_closed, counter.StatusCode);
        Assert.Equal("C1", counter.Code);
        Assert.Equal(_noon, counter.EndPlan);
    }

    [Fact]
    public async Task An_arrival_cancelled_by_status_command_releases_gate_and_belt()
    {
        await using var context = await FlightServices.ContextAsync(nameof(An_arrival_cancelled_by_status_command_releases_gate_and_belt));
        var flight = ArrivalFlight.Create("TK", "TK301", _noon, "LHR", "I");
        context.Add(flight);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        flight.AddGate("G1").UpdateStatus("OPEN");
        flight.AddBelt("B1").UpdateStatus("OPEN");
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new UpdateFlightStatusCommandHandler<ArrivalFlight>(context, FlightServices.Rules,
            new ResourceAutoCloseService(context, new GanttResourceColorTests.NoConfig(), new CloseCode(), TimeProvider.System));
        await handler.HandleAsync(new UpdateFlightStatusCommand<ArrivalFlight>(flight.Id, "CNL"), CancellationToken.None);

        Assert.All(await context.Set<OpsArrivalGate>().ToListAsync(TestContext.Current.CancellationToken), r => Assert.Equal(_closed, r.StatusCode));
        Assert.All(await context.Set<OpsArrivalBelt>().ToListAsync(TestContext.Current.CancellationToken), r => Assert.Equal(_closed, r.StatusCode));
    }

    [Fact]
    public async Task An_inbound_INV_is_ignored()
    {
        await using var context = await FlightServices.ContextAsync(nameof(An_inbound_INV_is_ignored));
        var flight = await DepartureWithResourcesAsync(context);

        await Service(context).PatchDepartureAsync(flight, new DepartureFlightUpdated("TK300", _noon, FlightStatusCode: "INV", TerminalCode: "T2"), CancellationToken.None);

        var saved = await context.Set<DepartureFlight>().SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(FlightStatusCodes.Scheduled, saved.Status);
        Assert.Equal("T2", saved.TerminalCode);
    }

    [Fact]
    public async Task A_cancelled_flight_is_not_on_the_gantt_or_in_the_unassigned_list()
    {
        await using var context = await FlightServices.ContextAsync(nameof(A_cancelled_flight_is_not_on_the_gantt_or_in_the_unassigned_list));
        var live = await DepartureWithResourcesAsync(context);
        var cancelled = DepartureFlight.Create("TK", "TK400", _noon, "LHR", "I");
        context.Add(cancelled);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        cancelled.AddGate("G2").SetPlan(_noon.AddHours(-1), _noon);
        var noGate = DepartureFlight.Create("TK", "TK500", _noon, "LHR", "I");
        context.Add(noGate);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        var cancelledNoGate = DepartureFlight.Create("TK", "TK600", _noon, "LHR", "I");
        context.Add(cancelledNoGate);
        cancelled.Cancel(_noon);
        cancelledNoGate.Cancel(_noon);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        var day = DateOnly.FromDateTime(_noon.UtcDateTime);

        var bars = await new GetGanttItemsQueryHandler(context, new GanttResourceColorTests.NoConfig()).HandleAsync(new GetGanttItemsQuery("Gate", day, day), CancellationToken.None);
        var unassigned = await new GetUnassignedFlightsQueryHandler(context).HandleAsync(new GetUnassignedFlightsQuery("Gate", day, day), CancellationToken.None);

        Assert.Equal(["G1"], bars.Select(b => b.ResourceCode));
        Assert.Equal([noGate.Id], unassigned.Select(i => i.FlightId));
        Assert.DoesNotContain(unassigned, i => i.FlightId == live.Id);
    }

    [Fact]
    public async Task A_pax_total_message_changes_only_the_total()
    {
        await using var context = await FlightServices.ContextAsync(nameof(A_pax_total_message_changes_only_the_total));
        var flight = DepartureFlight.Create("TK", "TK300", _noon, "LHR", "I");
        flight.UpdatePaxCounts(100, 10, 2, 60, 30, 10, 8, 2);
        context.Add(flight);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await Service(context).PatchDepartureAsync(flight, new DepartureFlightUpdated("TK300", _noon, PaxTotal: 120), CancellationToken.None);

        var load = (await context.Set<DepartureFlight>().SingleAsync(TestContext.Current.CancellationToken)).LoadInfo;
        Assert.Equal(120, load.PaxTotal);
        Assert.Equal((10, 2, 60, 30, 10, 8, 2),
            (load.PaxTransit, load.PaxAssistanceRequired, load.Pax1, load.Pax2, load.Pax3, load.CrewNumber, load.CrewCockpit));
    }

    [Fact]
    public async Task A_message_without_pax_total_leaves_all_pax_counts()
    {
        await using var context = await FlightServices.ContextAsync(nameof(A_message_without_pax_total_leaves_all_pax_counts));
        var flight = ArrivalFlight.Create("TK", "TK301", _noon, "LHR", "I");
        flight.UpdatePaxCounts(100, 10, 2, 60, 30, 10, 8, 2);
        context.Add(flight);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await Service(context).PatchArrivalAsync(flight, new ArrivalFlightUpdated("TK301", _noon, TerminalCode: "T1"), CancellationToken.None);

        var load = (await context.Set<ArrivalFlight>().SingleAsync(TestContext.Current.CancellationToken)).LoadInfo;
        Assert.Equal((100, 10, 2), (load.PaxTotal, load.PaxTransit, load.PaxAssistanceRequired));
    }
}
