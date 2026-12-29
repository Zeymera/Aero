using Aero.Fids.Contracts.Responses;

namespace Aero.Fids.Application.AirlineLogos;

/// <summary>Logo management for the signed-in user's tenant (the scoped database).</summary>
public interface IAirlineLogoService
{
    /// <summary>Every stored logo, without bytes, ordered by airline code and size name.</summary>
    Task<IReadOnlyList<AirlineLogoResponse>> ListAsync(CancellationToken ct);

    /// <summary>
    /// Validates the file and stores it as uploaded under the airline code and size name. An existing logo with the same code and size name
    /// (any letter case) is replaced. Throws <see cref="Aero.Fids.Domain.FidsValidationException"/> for a file or name that is not allowed.
    /// </summary>
    Task<AirlineLogoUploadResult> UploadAsync(string airlineCode, string sizeName, byte[] data, string uploadedBy, CancellationToken ct);

    Task<bool> DeleteAsync(string airlineCode, string sizeName, CancellationToken ct);
}

public sealed record AirlineLogoUploadResult(AirlineLogoResponse Logo, bool Replaced);
