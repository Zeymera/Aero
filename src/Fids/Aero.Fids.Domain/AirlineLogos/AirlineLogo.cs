namespace Aero.Fids.Domain.AirlineLogos;

/// <summary>
/// One uploaded image of one airline, kept as uploaded. FIDS has one database per tenant, so the tenant is the database. The airline code is
/// stored upper case and the size name lower case, which makes the unique key (code, size) case-insensitive.
/// </summary>
public sealed class AirlineLogo
{
    public const int MaxCodeLength = 20;
    public const int MaxSizeNameLength = 20;

    public long Id { get; private set; }
    public string AirlineCode { get; private set; } = string.Empty;
    public string SizeName { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public byte[] ImageData { get; private set; } = [];
    public int Width { get; private set; }
    public int Height { get; private set; }

    /// <summary>SHA-256 of the image bytes, lower case hex. It is the ETag of the served image.</summary>
    public string Checksum { get; private set; } = string.Empty;

    public DateTimeOffset UploadedAt { get; private set; }
    public string UploadedBy { get; private set; } = string.Empty;

    private AirlineLogo() { }

    public static AirlineLogo Create(
        string airlineCode, string sizeName, string contentType, byte[] imageData, int width, int height, string checksum, DateTimeOffset uploadedAt, string uploadedBy)
    {
        var logo = new AirlineLogo { AirlineCode = airlineCode, SizeName = sizeName };
        logo.Replace(contentType, imageData, width, height, checksum, uploadedAt, uploadedBy);
        return logo;
    }

    public void Replace(string contentType, byte[] imageData, int width, int height, string checksum, DateTimeOffset uploadedAt, string uploadedBy)
    {
        ContentType = contentType;
        ImageData = imageData;
        Width = width;
        Height = height;
        Checksum = checksum;
        UploadedAt = uploadedAt;
        UploadedBy = uploadedBy;
    }
}
