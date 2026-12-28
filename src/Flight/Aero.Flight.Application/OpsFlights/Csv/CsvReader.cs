using System.Text;

namespace Aero.Flight.Application.OpsFlights.Csv;

public sealed class CsvFormatException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public sealed record CsvRecord(int Line, IReadOnlyList<string> Cells);

public sealed record CsvTable(char Delimiter, IReadOnlyList<string> Headers, IReadOnlyList<CsvRecord> Rows);

public static class CsvReader
{
    public const int MaxBytes = 1024 * 1024;
    public const int MaxRows = 1000;

    public static CsvTable Read(byte[] bytes, int maxBytes = MaxBytes, int maxRows = MaxRows)
    {
        if (bytes.Length > maxBytes)
            throw new CsvFormatException("CSV_TOO_LARGE", $"The file is larger than {maxBytes / 1024} KB.");

        string text;
        try
        {
            text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            throw new CsvFormatException("CSV_NOT_UTF8", "The file is not UTF-8. Save it as \"CSV UTF-8\".");
        }
        if (text.Length > 0 && text[0] == '\uFEFF')
            text = text[1..];

        var delimiter = DetectDelimiter(text);
        var records = Parse(text, delimiter);

        if (records.Count == 0)
            throw new CsvFormatException("CSV_NO_HEADER", "The file is empty: the first line must be the header with the column names.");

        var headers = records[0].Cells.Select(h => h.Trim()).ToList();
        var rows = records.Skip(1).ToList();
        if (rows.Count > maxRows)
            throw new CsvFormatException("CSV_TOO_MANY_ROWS", $"The file has {rows.Count} data rows; the limit is {maxRows}.");

        return new CsvTable(delimiter, headers, rows);
    }

    // The header line decides: the delimiter (comma or semicolon) that appears more often outside quotes; a tie is a comma.
    internal static char DetectDelimiter(string text)
    {
        int commas = 0, semicolons = 0;
        var quoted = false;
        foreach (var c in text)
        {
            if (c == '"') quoted = !quoted;
            else if (quoted) continue;
            else if (c is '\n' or '\r') { if (commas + semicolons > 0) break; }
            else if (c == ',') commas++;
            else if (c == ';') semicolons++;
        }
        return semicolons > commas ? ';' : ',';
    }

    private static List<CsvRecord> Parse(string text, char delimiter)
    {
        var records = new List<CsvRecord>();
        var cells = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        var wasQuoted = false;
        var line = 1;
        var recordLine = 1;
        var i = 0;

        void EndCell()
        {
            cells.Add(wasQuoted ? cell.ToString() : cell.ToString().Trim());
            cell.Clear();
            wasQuoted = false;
        }

        void EndRecord()
        {
            EndCell();
            // A blank line is no row.
            if (!(cells.Count == 1 && cells[0].Length == 0))
                records.Add(new CsvRecord(recordLine, cells.ToArray()));
            cells = [];
        }

        while (i < text.Length)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else quoted = false;
                }
                else
                {
                    if (c == '\n') line++;
                    cell.Append(c);
                }
            }
            else if (c == '"' && cell.ToString().Trim().Length == 0)
            {
                quoted = true;
                wasQuoted = true;
                cell.Clear();
            }
            else if (c == delimiter)
            {
                EndCell();
            }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                EndRecord();
                line++;
                recordLine = line;
            }
            else
            {
                cell.Append(c);
            }
            i++;
        }

        if (quoted)
            throw new CsvFormatException("CSV_BAD_FORMAT", $"A quoted value starting on line {recordLine} is never closed.");
        if (cell.Length > 0 || cells.Count > 0)
            EndRecord();
        return records;
    }
}
