namespace Aero.Flight.Application.OpsFlights;

internal static class FlightNumberFormat
{
    public const int MaxLength = 8;
    public const int MinCodeLength = 2;
    public const int MaxCodeLength = 3;
    public const int MaxNumberLength = 5;

    public static string? Validate(string? flightNumber)
    {
        if (string.IsNullOrWhiteSpace(flightNumber))
            return null;

        var trimmed = flightNumber.Trim();
        if (trimmed.Length > MaxLength)
            return $"The flight number can be at most {MaxLength} characters.";
        if (!TrySplit(trimmed, out var code, out var number))
            return "Enter a code followed by a number, e.g. \"TK 2563\".";

        if (code.Length is < MinCodeLength or > MaxCodeLength)
            return "The code portion must be 2 to 3 characters.";
        if (!code.All(char.IsLetterOrDigit) || !code.Any(char.IsLetter))
            return "The code portion can only contain letters and digits, and at least one letter.";
        if (number.Length > MaxNumberLength || !number.All(char.IsAsciiDigit))
            return "The number portion must be 1 to 5 digits.";

        return null;
    }

    public static bool IsValid(string? flightNumber) =>
        !string.IsNullOrWhiteSpace(flightNumber) && Validate(flightNumber) is null;

    public static string Normalize(string? flightNumber)
    {
        if (string.IsNullOrWhiteSpace(flightNumber))
            return flightNumber ?? string.Empty;

        var trimmed = flightNumber.Trim();
        if (!TrySplit(trimmed, out var code, out var number))
            return trimmed;

        code = code.ToUpperInvariant();
        return code.Length + number.Length < MaxLength ? $"{code} {number}" : $"{code}{number}";
    }

    // With a space the number is what follows the last space, so "U2 1234" and "9W 123" keep their digit in the code.
    // Without a space the number is the trailing run of digits ("9W123"); "U21234" cannot be told apart from code "U".
    private static bool TrySplit(string trimmed, out string code, out string number)
    {
        var space = trimmed.LastIndexOfAny([' ', '\t']);
        var i = space >= 0 ? space + 1 : trimmed.Length;
        if (space < 0)
            while (i > 0 && char.IsDigit(trimmed[i - 1]))
                i--;

        if (i == 0 || i == trimmed.Length)
        {
            code = "";
            number = "";
            return false;
        }

        code = trimmed[..i].TrimEnd();
        number = trimmed[i..];
        return code.Length > 0;
    }
}
