using Aero.Flight.Contracts.Responses.Metadatas;
using Aero.Flight.Domain.Metadatas;
using System.Linq.Expressions;

namespace Aero.Flight.Application.Metadatas;

public sealed class CheckinClassReader : IMetadataReader<CheckinClass, CheckinClassResponse>
{
    public string GetCode(CheckinClass entity) => entity.Id;

    public CheckinClassResponse ToResponse(CheckinClass e) => new(e.Id, e.Description, e.IsDefault, e.SortOrder, e.IsActive);

    public Expression<Func<CheckinClass, string>> CodeSelector { get; } = e => e.Id;

    public Expression<Func<CheckinClass, CheckinClassResponse>> Projection { get; } =
        e => new CheckinClassResponse(e.Id, e.Description, e.IsDefault, e.SortOrder, e.IsActive);
}
