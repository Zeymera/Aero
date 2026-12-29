using Aero.Fids.Contracts.Responses;

namespace Aero.Fids.Application.AirlineLogos;

/// <summary>Logo management for the signed-in user's tenant (the scoped database).</summary>
public interface IAirlineLogoService
{
    /// <summary>Every stored entry, without bytes, ordered by airline code, size name and purpose.</summary>
    Task<IReadOnlyList<AirlineLogoResponse>> ListAsync(CancellationToken ct);

    /// <summary>
    /// Validates the file and stores it as uploaded under the airline code, size name and purpose (null or empty for the normal logo). An existing
    /// entry with the same key (any letter case), image or text, is replaced. Throws <see cref="Aero.Fids.Domain.FidsValidationException"/> for a file or name that is not allowed.
    /// </summary>
    Task<AirlineLogoUploadResult> UploadAsync(string airlineCode, string sizeName, string? purpose, byte[] data, string uploadedBy, CancellationToken ct);

    /// <summary>
    /// Stores a text instead of an image under the same key. <paramref name="defaultText"/> is shown for a language without a text of its own;
    /// <paramref name="texts"/> is by screen language code (a blank value is left out). At most 100 characters each. An existing entry with the same key is replaced.
    /// </summary>
    Task<AirlineLogoUploadResult> SaveTextAsync(
        string airlineCode, string sizeName, string? purpose, string defaultText, IReadOnlyDictionary<string, string>? texts, string uploadedBy, CancellationToken ct);

    Task<bool> DeleteAsync(string airlineCode, string sizeName, string? purpose, CancellationToken ct);
}

public sealed record AirlineLogoUploadResult(AirlineLogoResponse Logo, bool Replaced);
