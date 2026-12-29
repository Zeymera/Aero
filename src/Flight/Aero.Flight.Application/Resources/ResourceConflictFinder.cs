using Aero.Flight.Application.Interfaces;
using Aero.Flight.Application.OpsFlights;
using Aero.Flight.Contracts.Responses.Flights;
using Aero.Flight.Domain.Metadatas;
using Aero.Flight.Domain.Ops;
using Aero.Flight.Domain.Ops.Resources;
using Microsoft.EntityFrameworkCore;

namespace Aero.Flight.Application.Resources;

public static class ResourceOverlap
{
    // Touching intervals (one ends when the other starts) do not overlap.
    public static (DateTimeOffset Start, DateTimeOffset End)? Window(DateTimeOffset startA, DateTimeOffset endA, DateTimeOffset startB, DateTimeOffset endB)
    {
        var start = startA > startB ? startA : startB;
        var end = endA < endB ? endA : endB;
        return start < end ? (start, end) : null;
    }

    // Marks every bar that shares its row with another flight's bar for an overlapping time.
    public static IReadOnlyList<GanttItem> Mark(IReadOnlyList<GanttItem> items)
    {
        var marked = new List<GanttItem>(items.Count);
        foreach (var item in items)
        {
            var conflicts = new List<ResourceConflictResponse>();
            foreach (var other in items)
            {
                if (ReferenceEquals(item, other)
                    || !string.Equals(item.ResourceCode, other.ResourceCode, StringComparison.OrdinalIgnoreCase)
                    || (item.FlightId == other.FlightId && item.Direction == other.Direction))
                    continue;

                if (Window(item.Start, item.End, other.Start, other.End) is { } window)
                    conflicts.Add(new ResourceConflictResponse(other.FlightDisplay, other.Direction, window.Start, window.End));
            }

            marked.Add(conflicts.Count == 0 ? item : item with { Conflicts = conflicts });
        }

        return marked;
    }
}

public interface IResourceConflictFinder
{
    Task<IReadOnlyList<ResourceConflictResponse>> FindAsync(ResourceBase resource, CancellationToken ct);
    Task<IReadOnlyList<ResourceConflictResponse>> FindAsync(OpsFlightParkPosition position, CancellationToken ct);
}

// Uses the interval the Gantt bar draws (actual when known, else plan) and ignores cancelled flights.
public sealed class ResourceConflictFinder(IFlightDbContext db) : IResourceConflictFinder
{
    public async Task<IReadOnlyList<ResourceConflictResponse>> FindAsync(ResourceBase resource, CancellationToken ct)
    {
        var begin = resource.BeginActual ?? resource.BeginPlan;
        var end = resource.EndActual ?? resource.EndPlan;
        if (string.IsNullOrEmpty(resource.Code) || begin is null || end is null)
            return [];

        var own = new Own(resource, begin.Value, end.Value);
        List<ResourceConflictResponse> found = [];
        switch (resource)
        {
            case OpsArrivalGate or OpsDepartureGate:
                found.AddRange(await FromAsync(db.Query<OpsArrivalGate>(), true, own, ct));
                found.AddRange(await FromAsync(db.Query<OpsDepartureGate>(), false, own, ct));
                break;
            case OpsArrivalBelt:
                found.AddRange(await FromAsync(db.Query<OpsArrivalBelt>(), true, own, ct));
                break;
            case OpsDepartureBelt:
                found.AddRange(await FromAsync(db.Query<OpsDepartureBelt>(), false, own, ct));
                break;
            case OpsCounter:
                found.AddRange(await FromAsync(db.Query<OpsCounter>(), false, own, ct));
                break;
        }

        return [.. found.OrderBy(c => c.Start)];
    }

    public async Task<IReadOnlyList<ResourceConflictResponse>> FindAsync(OpsFlightParkPosition position, CancellationToken ct)
    {
        var begin = position.BeginActual ?? position.BeginPlan;
        var end = position.EndActual ?? position.EndPlan;
        var code = position.Code;
        if (string.IsNullOrEmpty(code))
            return [];

        var id = position.Id;
        var rows = await db.Query<OpsFlightParkPosition>()
            .Where(s => s.Code == code && s.Id != id && (s.BeginActual ?? s.BeginPlan) < end && (s.EndActual ?? s.EndPlan) > begin)
            .Select(s => new
            {
                s.ArrivalFlightId,
                s.DepartureFlightId,
                Begin = s.BeginActual ?? s.BeginPlan,
                End = s.EndActual ?? s.EndPlan,
                ArrivalNumber = s.ArrivalFlight != null ? s.ArrivalFlight.FlightNumber : null,
                ArrivalCancelled = s.ArrivalFlight == null || s.ArrivalFlight.Status == FlightStatusCodes.Cancelled,
                DepartureNumber = s.DepartureFlight != null ? s.DepartureFlight.FlightNumber : null,
                DepartureCancelled = s.DepartureFlight == null || s.DepartureFlight.Status == FlightStatusCodes.Cancelled,
            })
            .ToListAsync(ct);

        List<ResourceConflictResponse> found = [];
        foreach (var row in rows)
        {
            var sameArrival = row.ArrivalFlightId is not null && row.ArrivalFlightId == position.ArrivalFlightId;
            var sameDeparture = row.DepartureFlightId is not null && row.DepartureFlightId == position.DepartureFlightId;
            var showArrival = !row.ArrivalCancelled;
            var showDeparture = !row.DepartureCancelled;
            if (sameArrival || sameDeparture || (!showArrival && !showDeparture))
                continue;

            var window = ResourceOverlap.Window(begin, end, row.Begin, row.End);
            if (window is null)
                continue;

            var direction = showArrival && showDeparture ? "Turnaround" : showArrival ? "Arrival" : "Departure";
            var display = FlightCodeFormatter.Format(showArrival ? row.ArrivalNumber : null, showDeparture ? row.DepartureNumber : null);
            found.Add(new ResourceConflictResponse(display, direction, window.Value.Start, window.Value.End));
        }

        return [.. found.OrderBy(c => c.Start)];
    }

    private async Task<List<ResourceConflictResponse>> FromAsync<T>(IQueryable<T> source, bool isArrival, Own own, CancellationToken ct)
        where T : ResourceBase
    {
        var code = own.Resource.Code;
        var begin = own.Begin;
        var end = own.End;
        var ownFlightId = own.IsArrival == isArrival ? own.Resource.FlightId : -1;
        var rows = await source
            .Where(r => r.Code == code && r.FlightId != ownFlightId && (r.BeginActual ?? r.BeginPlan) < end && (r.EndActual ?? r.EndPlan) > begin)
            .Select(r => new { r.FlightId, Begin = r.BeginActual ?? r.BeginPlan, End = r.EndActual ?? r.EndPlan })
            .ToListAsync(ct);
        if (rows.Count == 0)
            return [];

        var ids = rows.Select(r => r.FlightId).Distinct().ToList();
        var numbers = isArrival
            ? await db.Query<ArrivalFlight>().Where(f => ids.Contains(f.Id) && f.Status != FlightStatusCodes.Cancelled).Select(f => new { f.Id, f.FlightNumber }).ToListAsync(ct)
            : await db.Query<DepartureFlight>().Where(f => ids.Contains(f.Id) && f.Status != FlightStatusCodes.Cancelled).Select(f => new { f.Id, f.FlightNumber }).ToListAsync(ct);
        var numberById = numbers.ToDictionary(n => n.Id, n => n.FlightNumber);

        List<ResourceConflictResponse> found = [];
        foreach (var row in rows)
        {
            if (!numberById.TryGetValue(row.FlightId, out var number) || row.Begin is not { } rowBegin || row.End is not { } rowEnd)
                continue;
            if (ResourceOverlap.Window(begin, end, rowBegin, rowEnd) is not { } window)
                continue;

            found.Add(new ResourceConflictResponse(number ?? string.Empty, isArrival ? "Arrival" : "Departure", window.Start, window.End));
        }

        return found;
    }

    private sealed record Own(ResourceBase Resource, DateTimeOffset Begin, DateTimeOffset End)
    {
        public bool IsArrival => Resource is OpsArrivalGate or OpsArrivalBelt;
    }
}
