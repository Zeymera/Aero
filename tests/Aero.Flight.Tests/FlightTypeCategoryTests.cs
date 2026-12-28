using Aero.Flight.Application.Metadatas;
using Aero.Flight.Domain.Metadatas;

namespace Aero.Flight.Tests;

public class FlightTypeCategoryTests
{
    [Fact]
    public void A_new_flight_type_is_passenger_and_the_reader_returns_the_category()
    {
        var type = (FlightType)Activator.CreateInstance(typeof(FlightType), nonPublic: true)!;
        var reader = new FlightTypeReader();

        Assert.Equal("P", type.Category);
        Assert.Equal("P", reader.ToResponse(type).Category);
        Assert.Equal("P", reader.Projection.Compile()(type).Category);
    }
}
