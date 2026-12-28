using Aero.Flight.Application.OpsFlights.Csv;

namespace Aero.Flight.Tests;

public class FlightCsvRowMapperTests
{
    private static FlightCsvMapped Map(string header, string row)
    {
        var columns = FlightCsvColumns.Resolve(header.Split(','));
        return FlightCsvRowMapper.Map(columns, new CsvRecord(2, row.Split(',')));
    }

    [Theory]
    [InlineData("A", true)]
    [InlineData("arr", true)]
    [InlineData("ARRIVAL", true)]
    [InlineData("d", false)]
    [InlineData("Dep", false)]
    public void Direction_aliases_are_accepted(string value, bool arrival)
    {
        var mapped = Map("direction,airline,flight_number,scheduled,other_airport", $"{value},TK,TK 1,2026-12-30 14:35,IST");
        Assert.Empty(mapped.Errors);
        Assert.Equal(arrival, mapped.Row!.IsArrival);
    }

    [Fact]
    public void An_unknown_direction_is_an_error()
    {
        var mapped = Map("direction,airline,flight_number,scheduled,other_airport", "X,TK,TK 1,2026-12-30 14:35,IST");
        Assert.Contains("not A, D, ARR or DEP", Assert.Single(mapped.Errors));
        Assert.Null(mapped.Row);
    }

    [Theory]
    [InlineData("2026-12-30 14:35")]
    [InlineData("2026-12-30T14:35")]
    [InlineData("30.12.2026 14:35")]
    [InlineData("2026-12-30 14:35:00")]
    public void Date_and_time_formats_are_read(string value)
    {
        var mapped = Map("direction,airline,flight_number,scheduled,other_airport", $"A,TK,TK 1,{value},IST");
        Assert.Equal(new DateTime(2026, 12, 30, 14, 35, 0), mapped.Row!.Scheduled);
    }

    [Fact]
    public void A_separate_date_and_time_column_are_combined()
    {
        var mapped = Map("direction,airline,flight_number,date,time,other_airport", "D,TK,TK 1,30.12.2026,9:05,IST");
        Assert.Empty(mapped.Errors);
        Assert.Equal(new DateTime(2026, 12, 30, 9, 5, 0), mapped.Row!.Scheduled);
    }

    [Fact]
    public void A_time_without_a_date_is_an_error()
    {
        var mapped = Map("direction,airline,flight_number,time,other_airport", "D,TK,TK 1,09:05,IST");
        Assert.Contains("has no date", Assert.Single(mapped.Errors));
    }

    [Fact]
    public void An_unreadable_date_and_missing_values_are_reported_together()
    {
        var mapped = Map("direction,airline,flight_number,scheduled,other_airport", "A,,,31/12/2026 2pm,");
        Assert.Equal(4, mapped.Errors.Count);
    }

    [Fact]
    public void Header_names_ignore_case_and_unknown_columns_are_listed()
    {
        var columns = FlightCsvColumns.Resolve(["Direction", "AIRLINE", "Flight Number", "Scheduled", "Other-Airport", "Gate", "Status"]);
        Assert.Empty(columns.Missing);
        Assert.Equal(["Gate", "Status"], columns.Ignored);
    }

    [Fact]
    public void Missing_required_columns_are_named()
    {
        var columns = FlightCsvColumns.Resolve(["direction", "airline"]);
        Assert.Equal(3, columns.Missing.Count);
    }

    [Fact]
    public void An_estimated_time_alone_takes_the_scheduled_day_and_rolls_over_midnight()
    {
        var same = Map("direction,airline,flight_number,scheduled,other_airport,estimated", "A,TK,TK 1,2026-12-30 14:35,IST,15:10");
        var next = Map("direction,airline,flight_number,scheduled,other_airport,estimated", "A,TK,TK 1,2026-12-30 23:50,IST,00:20");
        Assert.Equal(new DateTime(2026, 12, 30, 15, 10, 0), same.Row!.Estimated);
        Assert.Equal(new DateTime(2026, 12, 31, 0, 20, 0), next.Row!.Estimated);
    }
}
