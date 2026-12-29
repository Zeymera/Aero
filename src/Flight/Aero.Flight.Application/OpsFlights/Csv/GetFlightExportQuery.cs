using Aero.Flight.Application.Interfaces;
using Aero.Flight.Application.OpsFlights.Queries;
using Aero.Flight.Application.OpsFlights.Validators;
using Aero.Flight.Contracts.Responses.Flights;
using Aero.Flight.Domain.Metadatas;
using Aero.Flight.Domain.Ops;
using Aero.Shared.Application;
using Aero.Shared.Application.Managers;
using Microsoft.EntityFrameworkCore;

namespace Aero.Flight.Application.OpsFlights.Csv;

public sealed record GetFlightExportQuery(
    DateOnly? FromDate,
    DateOnly? ToDate,
    IReadOnlyList<string>? Directions = null,
    string? AirlineCode = null,
    string? Search = null,
    IReadOnlyList<string>? TerminalCodes = null,
    IReadOnlyList<string>? CountryTypes = null,
    IReadOnlyList<string>? Statuses = null,
    IReadOnlyList<string>? FlightTypeCodes = null,
    bool ExcludeCancelled = false);

public sealed record FlightExport(DateOnly From, DateOnly To, string TimeZone, IReadOnlyList<FlightExportRow> Rows);

public sealed class GetFlightExportQueryHandler(IFlightDbContext db, IAeroConfigManager aeroConfig, TimeProvider clock)
    : IQueryHandler<GetFlightExportQuery, FlightExport>
{
    private sealed record DelayRaw(string DelayCode, decimal? DelayMinutes);

    private sealed record Raw(
        bool IsArrival, string AirlineCode, string FlightNumber, DateOnly FlightDate, DateTimeOffset Scheduled,
        DateTimeOffset? Estimated, DateTimeOffset? TakeOff, DateTimeOffset? TouchDown, DateTimeOffset? OnBlock, DateTimeOffset? OffBlock, string Other, string Via, string? Registration, string? AircraftType,
        string FlightType, string Status, string? Terminal, List<string> Gates, List<string> Belts, List<string> Counters,
        List<string> Stands, List<DelayRaw> Delays, int? PaxTotal);

    public async Task<FlightExport> HandleAsync(GetFlightExportQuery query, CancellationToken ct)
    {
        var zoneId = await aeroConfig.GetAsync(FlightDay.TimeZoneConfigName, ct);
        var zone = zoneId is not null && TimeZoneInfo.TryFindSystemTimeZoneById(zoneId, out var found) ? found : TimeZoneInfo.Utc;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone).DateTime);
        var (from, to) = FlightDateWindow.Resolve(
            query.FromDate, query.ToDate, today,
            await aeroConfig.GetIntAsync(FlightDateWindow.DefaultDaysConfigName, FlightDateWindow.FallbackDefaultDays, ct),
            await aeroConfig.GetIntAsync(FlightDateWindow.MaxDaysConfigName, FlightDateWindow.FallbackMaxDays, ct));

        var filter = new FlightFilter(
            query.Directions, query.AirlineCode, query.Search, query.TerminalCodes, query.CountryTypes, query.Statuses, query.FlightTypeCodes);

        var raws = new List<Raw>();
        if (filter.IncludesArrivals)
        {
            raws.AddRange(await filter.Apply(db.Query<ArrivalFlight>()).Where(a => a.FlightDate >= from && a.FlightDate <= to)
                .Select(a => new Raw(true, a.AirlineCode, a.FlightNumber, a.FlightDate, a.Sta, a.Eta, null, a.TouchDown, a.OnBlock, null, a.OriginAirportCode, a.PreviousAirportCode,
                    a.AircraftCode, a.AircraftTypeCode, a.FlightTypeCode, a.Status, a.TerminalCode,
                    a.OpsGates.Where(g => g.Code != null).Select(g => g.Code!).ToList(),
                    a.OpsBelts.Where(b => b.Code != null).Select(b => b.Code!).ToList(),
                    new List<string>(),
                    a.ParkPositions.Where(p => p.Code != null).Select(p => p.Code!).ToList(),
                    a.Delays.Select(d => new DelayRaw(d.DelayCode, d.DelayMinutes)).ToList(),
                    a.LoadInfo.PaxTotal)).ToListAsync(ct));
        }
        if (filter.IncludesDepartures)
        {
            raws.AddRange(await filter.Apply(db.Query<DepartureFlight>()).Where(d => d.FlightDate >= from && d.FlightDate <= to)
                .Select(d => new Raw(false, d.AirlineCode, d.FlightNumber, d.FlightDate, d.Std, d.Etd, d.TakeOff, null, null, d.OffBlock, d.DestinationAirportCode, d.NextAirportCode,
                    d.AircraftCode, d.AircraftTypeCode, d.FlightTypeCode, d.Status, d.TerminalCode,
                    d.OpsGates.Where(g => g.Code != null).Select(g => g.Code!).ToList(),
                    d.OpsBelts.Where(b => b.Code != null).Select(b => b.Code!).ToList(),
                    d.OpsCounters.Where(c => c.Code != null).Select(c => c.Code!).ToList(),
                    d.ParkPositions.Where(p => p.Code != null).Select(p => p.Code!).ToList(),
                    d.Delays.Select(x => new DelayRaw(x.DelayCode, x.DelayMinutes)).ToList(),
                    d.LoadInfo.PaxTotal)).ToListAsync(ct));
        }

        if (query.ExcludeCancelled)
            raws.RemoveAll(r => string.Equals(r.Status, FlightStatusCodes.Cancelled, StringComparison.OrdinalIgnoreCase));

        var airlineCodes = raws.Select(r => r.AirlineCode).Distinct().ToList();
        var iata = (await db.Query<Airline>().Where(a => airlineCodes.Contains(a.Id)).Select(a => new { a.Id, a.IataCode }).ToListAsync(ct))
            .ToDictionary(a => a.Id, a => a.IataCode, StringComparer.OrdinalIgnoreCase);

        var rows = raws
            .OrderBy(r => r.Scheduled).ThenBy(r => r.IsArrival ? 0 : 1).ThenBy(r => r.FlightNumber, StringComparer.Ordinal)
            .Select(r => new FlightExportRow(
                r.IsArrival ? "A" : "D",
                iata.GetValueOrDefault(r.AirlineCode) is { Length: > 0 } code ? code : r.AirlineCode,
                r.FlightNumber, r.FlightDate,
                TimeZoneInfo.ConvertTime(r.Scheduled, zone),
                r.Estimated is { } e ? TimeZoneInfo.ConvertTime(e, zone) : null,
                ActualOf(r) is { } a ? TimeZoneInfo.ConvertTime(a, zone) : null,
                r.Other, r.Via == r.Other ? null : r.Via, r.Registration, r.AircraftType, r.FlightType, r.Status, r.Terminal,
                Join(r.Gates), Join(r.Belts), Join(r.Counters), Join(r.Stands),
                r.Delays.Any(d => d.DelayMinutes is not null) ? r.Delays.Sum(d => d.DelayMinutes ?? 0) : null,
                Join(r.Delays.Select(d => d.DelayCode).Distinct().ToList()),
                r.PaxTotal))
            .ToList();

        return new FlightExport(from, to, zone.Id, rows);
    }

    private static DateTimeOffset? ActualOf(Raw r) =>
        r.IsArrival ? FlightTimeRules.ArrivalActual(r.Scheduled, r.Estimated, r.TouchDown, r.OnBlock) : FlightTimeRules.DepartureActual(r.Scheduled, r.Estimated, r.OffBlock, r.TakeOff);

    private static string? Join(List<string> codes) => codes.Count == 0 ? null : string.Join(" ", codes.Distinct());
}

public static class FlightExportCsv
{
    public static readonly string[] Header =
    [
        "direction", "airline", "flight_number", "flight_date", "scheduled", "estimated", "actual", "other_airport",
        "via_airport", "registration", "aircraft_type", "flight_type", "status", "terminal", "gate", "belt", "counter",
        "stand", "delay_minutes", "delay_code", "pax_total",
    ];

    public static byte[] ToBytes(IEnumerable<FlightExportRow> rows, char delimiter)
    {
        var lines = new List<IReadOnlyList<string?>> { Header };
        lines.AddRange(rows.Select(r => (IReadOnlyList<string?>)
        [
            r.Direction, r.AirlineCode, r.FlightNumber, r.FlightDate.ToString("yyyy-MM-dd"), Time(r.Scheduled), Time(r.Estimated), Time(r.Actual),
            r.OtherAirport, r.ViaAirport, r.Registration, r.AircraftType, r.FlightType, r.Status, r.Terminal, r.Gate, r.Belt, r.Counter,
            r.Stand, r.DelayMinutes?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), r.DelayCode,
            r.PaxTotal?.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ]));
        return CsvWriter.ToBytes(lines, delimiter);
    }

    private static string? Time(DateTimeOffset? value) => value?.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
}
