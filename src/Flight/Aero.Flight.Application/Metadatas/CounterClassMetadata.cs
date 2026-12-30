using Aero.Flight.Contracts.Responses.Metadatas;
using Aero.Flight.Domain.Metadatas;
using System.Linq.Expressions;

namespace Aero.Flight.Application.Metadatas;

public sealed class CounterClassReader : IMetadataReader<CounterClass, CounterClassResponse>
{
    public string GetCode(CounterClass entity) => entity.Id;

    public CounterClassResponse ToResponse(CounterClass e) => new(e.Id, e.Description, e.IsDefault, e.SortOrder, e.IsActive);

    public Expression<Func<CounterClass, string>> CodeSelector { get; } = e => e.Id;

    public Expression<Func<CounterClass, CounterClassResponse>> Projection { get; } =
        e => new CounterClassResponse(e.Id, e.Description, e.IsDefault, e.SortOrder, e.IsActive);
}
