using System.Text;

namespace Aero.Flight.Application.OpsFlights.Csv;

public static class CsvWriter
{
    public const char Comma = ',';
    public const char Semicolon = ';';

    // Comma unless the caller asks for a semicolon (the usual list separator of Turkish Excel).
    public static char ParseDelimiter(string? value) => value is ";" or "semicolon" ? Semicolon : Comma;

    public static byte[] ToBytes(IEnumerable<IReadOnlyList<string?>> lines, char delimiter)
    {
        var text = new StringBuilder();
        foreach (var line in lines)
            text.Append(string.Join(delimiter, line.Select(v => Cell(v, delimiter)))).Append("\r\n");
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text.ToString())];
    }

    public static string Cell(string? value, char delimiter)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        if (value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
            value = "'" + value;

        return value.Contains(delimiter) || value.Contains('"') || value.Contains('\n') || value.Contains('\r')
            || value[0] == ' ' || value[^1] == ' '
            ? "\"" + value.Replace("\"", "\"\"") + "\""
            : value;
    }
}
