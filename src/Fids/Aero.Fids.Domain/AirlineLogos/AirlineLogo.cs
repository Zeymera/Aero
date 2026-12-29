namespace Aero.Fids.Domain.AirlineLogos;

/// <summary>What an entry holds: an uploaded image, or a short text shown instead of an image.</summary>
public enum AirlineLogoKind
{
    Image = 0,
    Text = 1,
}

/// <summary>
/// One entry of one airline for a size name and a purpose: an uploaded image kept as uploaded, or a short text (one value per screen language and
/// a default). FIDS has one database per tenant, so the tenant is the database. The airline code and the purpose are stored upper case and the
/// size name lower case, which makes the unique key (code, size, purpose) case-insensitive. The empty purpose is the normal logo; any other
/// purpose (a check-in class code such as BUSINESS, or a custom one) is the logo for that purpose only. A text entry has empty image columns.
/// </summary>
public sealed class AirlineLogo
{
    public const int MaxCodeLength = 20;
    public const int MaxSizeNameLength = 20;
    public const int MaxPurposeLength = 20;
    public const int MaxTextLength = 100;

    private readonly List<AirlineLogoText> _texts = [];

    public long Id { get; private set; }
    public string AirlineCode { get; private set; } = string.Empty;
    public string SizeName { get; private set; } = string.Empty;

    /// <summary>Empty for the normal logo.</summary>
    public string Purpose { get; private set; } = string.Empty;

    public AirlineLogoKind Kind { get; private set; }
    public string ContentType { get; private set; } = string.Empty;
    public byte[] ImageData { get; private set; } = [];
    public int Width { get; private set; }
    public int Height { get; private set; }

    /// <summary>SHA-256 of the image bytes, lower case hex. It is the ETag of the served image. Empty for a text entry.</summary>
    public string Checksum { get; private set; } = string.Empty;

    /// <summary>The text of a text entry for a language that has no value of its own; null for an image.</summary>
    public string? DefaultText { get; private set; }

    /// <summary>The text per language code of a text entry.</summary>
    public IReadOnlyList<AirlineLogoText> Texts => _texts;

    public DateTimeOffset UploadedAt { get; private set; }
    public string UploadedBy { get; private set; } = string.Empty;

    private AirlineLogo() { }

    public static AirlineLogo CreateImage(
        string airlineCode, string sizeName, string purpose, string contentType, byte[] imageData, int width, int height, string checksum,
        DateTimeOffset uploadedAt, string uploadedBy)
    {
        var logo = new AirlineLogo { AirlineCode = airlineCode, SizeName = sizeName, Purpose = purpose };
        logo.ReplaceWithImage(contentType, imageData, width, height, checksum, uploadedAt, uploadedBy);
        return logo;
    }

    public static AirlineLogo CreateText(
        string airlineCode, string sizeName, string purpose, string defaultText, IReadOnlyDictionary<string, string> texts, DateTimeOffset uploadedAt, string uploadedBy)
    {
        var logo = new AirlineLogo { AirlineCode = airlineCode, SizeName = sizeName, Purpose = purpose };
        logo.ReplaceWithText(defaultText, texts, uploadedAt, uploadedBy);
        return logo;
    }

    /// <summary>Makes the entry an image. A text entry loses its texts.</summary>
    public void ReplaceWithImage(string contentType, byte[] imageData, int width, int height, string checksum, DateTimeOffset uploadedAt, string uploadedBy)
    {
        Kind = AirlineLogoKind.Image;
        ContentType = contentType;
        ImageData = imageData;
        Width = width;
        Height = height;
        Checksum = checksum;
        DefaultText = null;
        _texts.Clear();
        UploadedAt = uploadedAt;
        UploadedBy = uploadedBy;
    }

    /// <summary>Makes the entry a text and empties the image columns. <paramref name="texts"/> is by language code.</summary>
    public void ReplaceWithText(string defaultText, IReadOnlyDictionary<string, string> texts, DateTimeOffset uploadedAt, string uploadedBy)
    {
        Kind = AirlineLogoKind.Text;
        ContentType = string.Empty;
        ImageData = [];
        Width = 0;
        Height = 0;
        Checksum = string.Empty;
        DefaultText = defaultText;

        foreach (var gone in _texts.Where(t => !texts.ContainsKey(t.LanguageCode)).ToList())
            _texts.Remove(gone);
        foreach (var (language, text) in texts)
        {
            var existing = _texts.FirstOrDefault(t => t.LanguageCode == language);
            if (existing is null)
                _texts.Add(AirlineLogoText.Create(language, text));
            else
                existing.Update(text);
        }

        UploadedAt = uploadedAt;
        UploadedBy = uploadedBy;
    }
}

/// <summary>The text of a text entry in one screen language (the language code as in the screen language list).</summary>
public sealed class AirlineLogoText
{
    public const int MaxLanguageCodeLength = 10;

    public long AirlineLogoId { get; private set; }
    public string LanguageCode { get; private set; } = string.Empty;
    public string Text { get; private set; } = string.Empty;

    private AirlineLogoText() { }

    public static AirlineLogoText Create(string languageCode, string text) => new() { LanguageCode = languageCode, Text = text };

    public void Update(string text) => Text = text;
}
