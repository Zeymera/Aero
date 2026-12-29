using Aero.Flight.Application.Metadatas;
using Aero.Flight.Domain.Metadatas;

namespace Aero.Flight.Tests;

public class CheckinClassTests
{
    [Fact]
    public void The_reader_returns_code_description_default_order_and_active()
    {
        var row = CheckinClass.Create("NORMAL", "Normal", 10, isDefault: true);
        var response = new CheckinClassReader().ToResponse(row);
        Assert.Equal(("NORMAL", "Normal", true, 10, true), (response.Code, response.Description, response.IsDefault, response.SortOrder, response.IsActive));
        Assert.Equal(response, new CheckinClassReader().Projection.Compile()(row));
    }

    [Fact]
    public void The_seed_file_has_the_four_owner_classes_and_one_default()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Flight", "Aero.Flight.Migrations", "Seeds", "checkin_classes.csv");
        var rows = File.ReadAllLines(path).Skip(1).Where(l => l.Length > 0).Select(l => l.Split(',')).ToList();
        Assert.Equal(["NORMAL", "BUSINESS", "FIRST", "PRIORITY"], rows.Select(r => r[0]));
        Assert.Equal(["NORMAL"], rows.Where(r => r[3] == "true").Select(r => r[0]));
    }
}
