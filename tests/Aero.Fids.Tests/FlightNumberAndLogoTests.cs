using System.IO.Compression;
using System.Text.Json;
using Aero.Fids.Domain.Boards;
using Aero.Fids.Domain.Flights;
using Aero.Fids.Web.Pages.Admin;
using Aero.Fids.Web.ScreenDesigns;
using Aero.Shared.Domain;
using Microsoft.Extensions.FileProviders;

namespace Aero.Fids.Tests;

// The flight number as received (items 194), the Airline code column of the Flights page, and the airline logo and name in the design package (195).
public class FlightNumberAndLogoTests
{
    private static readonly DateTimeOffset _scheduled = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    private static FidsFlightDesignator D(string code, string number, string? name = null) => new(code, number, name);

    private static FidsFlight Flight(params FidsFlightDesignator[] designators) =>
        new(1, FlightTypes.Departure, designators, DateOnly.FromDateTime(_scheduled.UtcDateTime), InternalFlightStatuses.Scheduled,
            _scheduled, "10:00", null, null, null, "ZMB", []);

    // ---- the Flights page ----

    [Fact]
    public void The_row_has_the_airline_code_in_its_own_column_and_the_flight_number_as_received()
    {
        var row = FlightRow.From(Flight(D("TYA", "Y 75201", "Tayaran")), "UTC");

        Assert.Equal("TYA", row.AirlineCode);
        Assert.Equal("Y 75201", row.Flight); // nothing in front of the number
        Assert.Equal("TYA", row.Airline); // no airline name on the flight: the code
    }

    [Fact]
    public void Code_shares_show_their_numbers_as_received_separated_by_commas()
    {
        var row = FlightRow.From(Flight(D("TK", "TK 2563", "Turkish Airlines"), D("LH", "LH 7001"), D("AZ", "AZ 4421")), "UTC");

        Assert.Equal("TK 2563", row.Flight);
        Assert.Equal("LH 7001, AZ 4421", row.CodeShares);
    }

    [Fact]
    public void The_airline_column_stays_the_name_or_the_code_when_there_is_no_name()
    {
        Assert.Equal("KL", FlightRow.From(Flight(D("KL", "KL 1001")), "UTC").Airline);
        Assert.Equal("KLM", FlightRow.From(Flight(D("KL", "KL 1001", "KLM")) with { AirlineName = "KLM" }, "UTC").Airline);
    }

    [Theory]
    [InlineData("TK 2563")]
    [InlineData("TK2563")] // without the space
    [InlineData("tk  2563")]
    [InlineData("2563")]
    [InlineData("k 25")]
    public void The_flight_number_filter_finds_the_number_with_or_without_spaces(string filter) =>
        Assert.True(FlightRow.MatchesFlightNumber(Flight(D("TK", "TK 2563")), filter));

    [Theory]
    [InlineData("TYAY75201")] // the old glued form: airline code and number
    [InlineData("TYA Y 75201")]
    [InlineData("tyay 75201")]
    [InlineData("Y75201")]
    public void The_flight_number_filter_still_finds_the_old_glued_form(string filter) =>
        Assert.True(FlightRow.MatchesFlightNumber(Flight(D("TYA", "Y 75201")), filter));

    [Fact]
    public void The_flight_number_filter_looks_at_code_shares_and_rejects_other_numbers()
    {
        var flight = Flight(D("TK", "TK 2563"), D("LH", "LH 7001"));

        Assert.True(FlightRow.MatchesFlightNumber(flight, "LH7001"));
        Assert.False(FlightRow.MatchesFlightNumber(flight, "TK 9999"));
        Assert.True(FlightRow.MatchesFlightNumber(flight, null));
        Assert.True(FlightRow.MatchesFlightNumber(flight, "  "));
    }

    [Fact]
    public void The_airline_filter_finds_the_code_or_the_name()
    {
        var flight = Flight(D("TK", "TK 2563", "Turkish Airlines"));

        Assert.True(FlightRow.MatchesAirline(flight, "tk"));
        Assert.True(FlightRow.MatchesAirline(flight, "turkish"));
        Assert.False(FlightRow.MatchesAirline(flight, "klm"));
    }

    [Fact]
    public void The_quick_filter_covers_the_airline_code_column()
    {
        var row = FlightRow.From(Flight(D("TYA", "Y 75201")), "UTC");

        Assert.True(row.MatchesSearch("TYA"));
        Assert.True(row.MatchesSearch("y 75201"));
        Assert.False(row.MatchesSearch("KLM"));
        Assert.True(row.MatchesSearch(null));
    }

    // ---- the design package ----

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
    [InlineData(DisplayClientTypes.DepartureFlightList)]
    [InlineData(DisplayClientTypes.ArrivalFlightList)]
    [InlineData(DisplayClientTypes.Counter)]
    [InlineData(DisplayClientTypes.Gate)]
    [InlineData(DisplayClientTypes.ArrivalBelt)]
    public void The_download_has_the_flight_cell_the_logo_sizes_and_the_rule_for_designers(string screenType)
    {
        var files = Download(screenType);

        var script = Text(files, "fids-screen.js");
        Assert.Contains("flight-cell", script);
        Assert.Contains("'list'", script);
        Assert.Contains("'arrival-belt'", script);
        Assert.Contains("'departure-belt'", script);
        Assert.Contains("data-fallback", script);
        Assert.Contains("{ tenant: tenant }", script); // a screen names its airport in the logo address
        Assert.Contains("params().tenant", Text(files, "sdk/v1/fids-client.js"));
        Assert.DoesNotContain("d.airlineCode + ' ' + d.flightNumber", script); // the number is shown as received
        Assert.Contains(".flight-cell__name", Text(files, "fids-screen.css"));

        var readme = Text(files, "README.md");
        Assert.Contains("Show the flight number as it is", readme);
        Assert.Contains("### Which size the standard design uses", readme);
        Assert.Contains("`arrival-belt`", readme);
        Assert.Contains("Name the airport in the address", readme);
    }

    [Theory]
    [InlineData(DisplayClientTypes.DepartureFlightList, "departures.json")]
    [InlineData(DisplayClientTypes.ArrivalFlightList, "arrivals.json")]
    [InlineData(DisplayClientTypes.Counter, "counter.json")]
    [InlineData(DisplayClientTypes.Gate, "gate.json")]
    [InlineData(DisplayClientTypes.ArrivalBelt, "belt.json")]
    public void The_sample_flight_numbers_carry_their_code_part_and_an_airline_code(string screenType, string sample)
    {
        using var data = JsonDocument.Parse(Text(Download(screenType), "sample-data/" + sample));
        var designators = data.RootElement.GetProperty("items").EnumerateArray()
            .SelectMany(i => i.GetProperty("designators").EnumerateArray()).ToList();

        Assert.NotEmpty(designators);
        foreach (var d in designators)
        {
            var code = d.GetProperty("airlineCode").GetString();
            var number = d.GetProperty("flightNumber").GetString();
            Assert.False(string.IsNullOrWhiteSpace(code));
            Assert.StartsWith(code + " ", number); // "KL 1001"
            Assert.False(string.IsNullOrWhiteSpace(d.GetProperty("airlineName").GetString()));
        }
    }

    [Fact]
    public void The_demo_pages_show_the_number_as_received()
    {
        var script = File.ReadAllText(Path.Combine(RepositoryRoot.Path, "src/Fids/Aero.Fids.Web/wwwroot/js/fids-resource-board.js"));
        Assert.DoesNotContain("d.airlineCode + d.flightNumber", script);
        Assert.Contains("return d.flightNumber;", script);
    }
}
