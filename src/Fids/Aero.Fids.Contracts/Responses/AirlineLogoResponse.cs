namespace Aero.Fids.Contracts.Responses;

/// <summary>
/// One stored entry without its bytes. The bytes of an image are served from /images/airlines/{code}/{size}?purpose={purpose}.
/// <see cref="Kind"/> is "image" or "text"; a text entry has empty image fields and its text in <see cref="DefaultText"/> and <see cref="Texts"/> (by language code).
/// </summary>
public sealed record AirlineLogoResponse(
    string AirlineCode, string SizeName, string ContentType, int Width, int Height, int ImageSizeBytes, string Checksum,
    DateTimeOffset UploadedAt, string UploadedBy,
    string Purpose = "", string Kind = "image", string? DefaultText = null, IReadOnlyDictionary<string, string>? Texts = null);
