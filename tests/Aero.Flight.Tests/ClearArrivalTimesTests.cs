using Aero.Flight.Application.OpsFlights.Commands;
using Aero.Flight.Application.OpsFlights.Validators;
using Aero.Flight.Contracts.Requests.Flights;
using Aero.Flight.Domain.Metadatas;
using Aero.Flight.Domain.Ops;
using Aero.Flight.Infrastructure.Persistence;
using Aero.Flight.Infrastructure.Persistence.Interceptors;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using System.Text.Json;
using static Aero.Flight.Tests.FlightServices;

namespace Aero.Flight.Tests;

public class ClearArrivalTimesTests
{
    private static readonly DateTimeOffset _noon = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static UpdateArrivalFlightRequest Request(DateTimeOffset? touchDown = null, DateTimeOffset? onBlock = null,
        bool clearTouchDown = false, bool clearOnBlock = false, DateTimeOffset? eta = null) =>
        new(_noon, "LHR", "J", "100", "SKD", Eta: eta, TouchDown: touchDown, OnBlock: onBlock,
            ClearTouchDown: clearTouchDown, ClearOnBlock: clearOnBlock);

    private static async Task<(AeroFlightDbContext Context, ArrivalFlight Flight)> TimedArrivalAsync(string name)
    {
        var context = await ContextAsync(name);
        var (_, flight) = await Creation(context).CreateArrivalAsync(new ArrivalFlightCreationInput("TK", "100", _noon, "LHR"), Ct);
        flight!.RecordTouchDown(_noon.AddMinutes(5));
        flight.RecordOnBlock(_noon.AddMinutes(15));
        await context.SaveChangesAsync(Ct);
        return (context, flight);
    }

    [Fact]
    public async Task The_clear_flags_remove_the_stored_times_and_the_actual_arrival_falls_back()
    {
        var (context, flight) = await TimedArrivalAsync(nameof(The_clear_flags_remove_the_stored_times_and_the_actual_arrival_falls_back));
        await using var _c = context;
        var eta = _noon.AddMinutes(2);

        await Update(context).ReplaceArrivalAsync(flight.Id, Request(clearOnBlock: true, eta: eta), Ct);
        Assert.Null(flight.OnBlock);
        Assert.Equal(_noon.AddMinutes(5), flight.TouchDown);
        Assert.Equal(_noon.AddMinutes(5), FlightTimeRules.ArrivalActual(flight.Sta, flight.Eta, flight.TouchDown, flight.OnBlock));

        await Update(context).ReplaceArrivalAsync(flight.Id, Request(clearTouchDown: true, eta: eta), Ct);
        Assert.Null(flight.TouchDown);
        Assert.Equal(eta, FlightTimeRules.ArrivalActual(flight.Sta, flight.Eta, flight.TouchDown, flight.OnBlock));

        await Update(context).ReplaceArrivalAsync(flight.Id, Request(), Ct);
        Assert.Equal(_noon, FlightTimeRules.ArrivalActual(flight.Sta, flight.Eta, flight.TouchDown, flight.OnBlock));
        Assert.Equal(FlightStatusCodes.Scheduled, flight.Status);
    }

    [Fact]
    public async Task Without_the_flags_a_missing_time_keeps_the_stored_one()
    {
        var (context, flight) = await TimedArrivalAsync(nameof(Without_the_flags_a_missing_time_keeps_the_stored_one));
        await using var _c = context;

        await Update(context).ReplaceArrivalAsync(flight.Id, Request(), Ct);

        Assert.Equal(_noon.AddMinutes(5), flight.TouchDown);
        Assert.Equal(_noon.AddMinutes(15), flight.OnBlock);
    }

    [Fact]
    public async Task Clearing_both_at_once_works_and_a_flag_with_a_time_is_invalid()
    {
        var (context, flight) = await TimedArrivalAsync(nameof(Clearing_both_at_once_works_and_a_flag_with_a_time_is_invalid));
        await using var _c = context;
        var validator = new UpdateArrivalFlightRequestValidator(new FixedClock(_noon.AddDays(1)));

        Assert.True((await validator.ValidateAsync(Request(clearTouchDown: true, clearOnBlock: true) with { FlightNumber = "TK 100" }, Ct)).IsValid);
        Assert.Contains((await validator.ValidateAsync(Request(touchDown: _noon, clearTouchDown: true) with { FlightNumber = "TK 100" }, Ct)).Errors, e => e.PropertyName == "TouchDown");
        Assert.Contains((await validator.ValidateAsync(Request(onBlock: _noon, clearOnBlock: true) with { FlightNumber = "TK 100" }, Ct)).Errors, e => e.PropertyName == "OnBlock");

        await Update(context).ReplaceArrivalAsync(flight.Id, Request(clearTouchDown: true, clearOnBlock: true), Ct);
        Assert.Null(flight.TouchDown);
        Assert.Null(flight.OnBlock);
    }

    [Fact]
    public async Task A_billed_flight_refuses_the_clear()
    {
        var (context, flight) = await TimedArrivalAsync(nameof(A_billed_flight_refuses_the_clear));
        await using var _c = context;
        flight.FlightUpdateStatus(FlightStatusCodes.Invoiced);
        await context.SaveChangesAsync(Ct);

        await Assert.ThrowsAsync<BilledFlightException>(() => Update(context).ReplaceArrivalAsync(
            flight.Id, Request(clearTouchDown: true, clearOnBlock: true), Ct));
        context.ChangeTracker.Clear();

        var stored = await context.Set<ArrivalFlight>().AsNoTracking().SingleAsync(Ct);
        Assert.Equal((_noon.AddMinutes(5), _noon.AddMinutes(15)), (stored.TouchDown, stored.OnBlock));
    }

    [Fact]
    public async Task The_clear_is_saved_and_published_as_a_null_change()
    {
        var options = new DbContextOptionsBuilder<AeroFlightDbContext>().UseInMemoryDatabase(nameof(The_clear_is_saved_and_published_as_a_null_change))
            .AddInterceptors(new FlightOutboxInterceptor(new HttpContextAccessor(), TimeProvider.System, new CounterKeys())).Options;
        await using var context = new AeroFlightDbContext(options);
        await SeedAsync(context);
        var (_, flight) = await Creation(context).CreateArrivalAsync(new ArrivalFlightCreationInput("TK", "100", _noon, "LHR"), Ct);
        flight!.RecordTouchDown(_noon.AddMinutes(5));
        flight.RecordOnBlock(_noon.AddMinutes(15));
        await context.SaveChangesAsync(Ct);
        var before = context.OutboxMessageSet.Count();

        await Update(context).ReplaceArrivalAsync(flight.Id, Request(clearTouchDown: true, clearOnBlock: true), Ct);

        var message = context.OutboxMessageSet.AsNoTracking().OrderBy(m => m.Id).Skip(before).Last();
        using var payload = JsonDocument.Parse(message.Payload);
        var changes = payload.RootElement.GetProperty("changes");
        Assert.Equal(JsonValueKind.Null, changes.GetProperty("touchDown").GetProperty("new").ValueKind);
        Assert.Equal(_noon.AddMinutes(5), changes.GetProperty("touchDown").GetProperty("old").GetDateTimeOffset());
        Assert.Equal(JsonValueKind.Null, changes.GetProperty("onBlock").GetProperty("new").ValueKind);
        Assert.Equal(JsonValueKind.Null, payload.RootElement.GetProperty("flight").GetProperty("onBlock").ValueKind);
        Assert.NotNull((await context.Set<ArrivalFlight>().AsNoTracking().SingleAsync(Ct)).UpdatedAt);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class CounterKeys : ISequenceKeyAllocator
    {
        private long _next = 5000;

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
}
