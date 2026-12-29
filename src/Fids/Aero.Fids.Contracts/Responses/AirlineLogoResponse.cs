namespace Aero.Fids.Contracts.Responses;

/// <summary>One stored logo without its bytes. The bytes are served from /images/airlines/{code}/{size}.</summary>
public sealed record AirlineLogoResponse(
    string AirlineCode, string SizeName, string ContentType, int Width, int Height, int ImageSizeBytes, string Checksum,
    DateTimeOffset UploadedAt, string UploadedBy);
