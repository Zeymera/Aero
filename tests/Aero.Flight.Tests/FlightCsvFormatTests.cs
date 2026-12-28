using System.Text;
using Aero.Flight.Application.OpsFlights.Csv;
using Aero.Flight.Contracts.Responses.Flights;

namespace Aero.Flight.Tests;

public class FlightCsvFormatTests
{
    private static byte[] Bytes(string text, bool bom = false) => [.. bom ? Encoding.UTF8.GetPreamble() : [], .. Encoding.UTF8.GetBytes(text)];

    [Fact]
    public void A_bom_is_skipped_and_the_comma_is_detected()
    {
        var table = CsvReader.Read(Bytes("direction,airline\r\nA,TK\r\n", bom: true));

        Assert.Equal(',', table.Delimiter);
        Assert.Equal(["direction", "airline"], table.Headers);
        Assert.Equal(["A", "TK"], table.Rows.Single().Cells);
    }

    [Fact]
    public void A_semicolon_file_is_detected_even_with_commas_inside_quotes()
    {
        var table = CsvReader.Read(Bytes("direction;airline;remarks\nA;TK;\"one, two\"\n"));

        Assert.Equal(';', table.Delimiter);
        Assert.Equal("one, two", table.Rows.Single().Cells[2]);
    }

    [Fact]
    public void Quotes_doubled_quotes_and_line_breaks_inside_a_value_are_read()
    {
        var table = CsvReader.Read(Bytes("a,b\n\"he said \"\"hi\"\"\",\"line1\nline2\"\nx,y\n"));

        Assert.Equal("he said \"hi\"", table.Rows[0].Cells[0]);
        Assert.Equal("line1\nline2", table.Rows[0].Cells[1]);
        Assert.Equal(2, table.Rows[0].Line);
        Assert.Equal(4, table.Rows[1].Line);
    }

    [Fact]
    public void Blank_lines_are_skipped_and_the_row_line_is_the_file_line()
    {
        var table = CsvReader.Read(Bytes("a,b\n\n1,2\n\n3,4"));

        Assert.Equal([3, 5], table.Rows.Select(r => r.Line));
    }

    [Fact]
    public void An_empty_file_has_no_header()
    {
        var error = Assert.Throws<CsvFormatException>(() => CsvReader.Read(Bytes("")));
        Assert.Equal("CSV_NO_HEADER", error.Code);
    }

    [Fact]
    public void More_than_the_row_limit_is_refused()
    {
        var text = "a\n" + string.Join("\n", Enumerable.Repeat("x", CsvReader.MaxRows + 1));
        Assert.Equal("CSV_TOO_MANY_ROWS", Assert.Throws<CsvFormatException>(() => CsvReader.Read(Bytes(text))).Code);

        var atLimit = "a\n" + string.Join("\n", Enumerable.Repeat("x", CsvReader.MaxRows));
        Assert.Equal(CsvReader.MaxRows, CsvReader.Read(Bytes(atLimit)).Rows.Count);
    }

    [Fact]
    public void A_file_over_one_megabyte_is_refused()
    {
        var error = Assert.Throws<CsvFormatException>(() => CsvReader.Read(new byte[CsvReader.MaxBytes + 1]));
        Assert.Equal("CSV_TOO_LARGE", error.Code);
    }

    [Fact]
    public void A_file_that_is_not_utf8_is_refused()
    {
        var error = Assert.Throws<CsvFormatException>(() => CsvReader.Read([0x61, 0x2C, 0xFF, 0xFE, 0x0A]));
        Assert.Equal("CSV_NOT_UTF8", error.Code);
    }

    [Fact]
    public void An_unclosed_quote_is_refused()
    {
        Assert.Equal("CSV_BAD_FORMAT", Assert.Throws<CsvFormatException>(() => CsvReader.Read(Bytes("a,b\n\"x,y\n"))).Code);
    }

    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("+cmd", "'+cmd")]
    [InlineData("-5", "'-5")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("TK 100", "TK 100")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"x\"", "\"say \"\"x\"\"\"")]
    [InlineData("=a,b", "\"'=a,b\"")]
    [InlineData("two\nlines", "\"two\nlines\"")]
    public void Cells_are_quoted_and_protected_against_formulas(string value, string expected)
    {
        Assert.Equal(expected, CsvWriter.Cell(value, ','));
    }

    [Fact]
    public void The_delimiter_decides_what_is_quoted()
    {
        Assert.Equal("a,b", CsvWriter.Cell("a,b", ';'));
        Assert.Equal("\"a;b\"", CsvWriter.Cell("a;b", ';'));
        Assert.Equal(';', CsvWriter.ParseDelimiter(";"));
        Assert.Equal(',', CsvWriter.ParseDelimiter(null));
    }

    [Fact]
    public void The_export_is_utf8_with_a_bom_iso_dates_and_24_hour_times_and_reads_back()
    {
        var offset = TimeSpan.FromHours(3);
        var row = new FlightExportRow("A", "TK", "TK 100", new DateOnly(2026, 12, 30), new DateTimeOffset(2026, 12, 30, 14, 5, 0, offset),
            null, new DateTimeOffset(2026, 12, 30, 14, 20, 0, offset), "IST", null, "TC-ABC", "A320", "J", "SKD", "T1", "G1", null, null, null,
            12.5m, "93", 150);
        var evil = row with { Registration = "=HYPERLINK(\"x\")", AirlineCode = "ÇA" };

        var bytes = FlightExportCsv.ToBytes([row, evil], ',');

        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        var table = CsvReader.Read(bytes);
        Assert.Equal(FlightExportCsv.Header, table.Headers);
        Assert.Equal("2026-12-30 14:05", table.Rows[0].Cells[4]);
        Assert.Equal("2026-12-30 14:20", table.Rows[0].Cells[6]);
        Assert.Equal("12.5", table.Rows[0].Cells[18]);
        Assert.Equal("'=HYPERLINK(\"x\")", table.Rows[1].Cells[9]);
        Assert.Equal("ÇA", table.Rows[1].Cells[1]);
        Assert.Equal(';', CsvReader.Read(FlightExportCsv.ToBytes([row], ';')).Delimiter);
    }
}
