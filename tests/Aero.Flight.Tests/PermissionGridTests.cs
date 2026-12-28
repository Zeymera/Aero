extern alias web;

using Aero.Flight.Domain.Identity;
using Aero.Shared.Domain.Identity;
using PermissionDto = web::Aero.Flight.Web.Services.Identity.PermissionDto;
using PermissionGrid = web::Aero.Flight.Web.Services.Identity.PermissionGrid;

namespace Aero.Flight.Tests;

public class PermissionGridTests
{
    private static readonly string[] _actions = ["view", "create", "update", "delete"];

    private static PermissionGrid Grid() => PermissionGrid.Build(
        Permissions.All.Concat(FlightPermissions.All).Select(p => new PermissionDto(p.Code, p.Description)));

    [Fact]
    public void Every_permission_code_has_exactly_one_cell_in_the_grid()
    {
        var cells = Grid().Rows.SelectMany(r => r.Cells.Values.Select(p => p.Code)).ToList();
        var all = Permissions.All.Concat(FlightPermissions.All).Select(p => p.Code).ToList();
        Assert.Equal(all.Order(StringComparer.Ordinal), cells.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_grid_has_the_four_standard_columns_and_the_two_billing_ones()
    {
        Assert.Equal([.. _actions, "invoice", "invoice-reverse"], Grid().Actions);
    }

    [Fact]
    public void Every_area_offers_all_four_actions_and_only_flights_adds_the_billing_ones()
    {
        var grid = Grid();
        Assert.Equal(
            ["Flights", "Metadata (lookups)", "Roles", "Rules", "Seasonal schedule", "Settings", "Users"],
            grid.Rows.Select(r => r.Area).Order(StringComparer.Ordinal));
        foreach (var row in grid.Rows)
            Assert.Equal(_actions, row.Cells.Keys.Where(_actions.Contains).OrderBy(a => Array.IndexOf(_actions, a)));
        Assert.Equal(["invoice", "invoice-reverse"], grid.Rows.Single(r => r.Area == "Flights").Cells.Keys.Where(a => !_actions.Contains(a)).Order());
        Assert.All(grid.Rows.Where(r => r.Area != "Flights"), r => Assert.Equal(4, r.Cells.Count));
    }

    [Fact]
    public void No_old_write_or_manage_code_is_offered()
    {
        var codes = Permissions.All.Concat(FlightPermissions.All).Select(p => p.Code).ToList();
        Assert.DoesNotContain(codes, c => c.EndsWith(".write", StringComparison.OrdinalIgnoreCase) || c.EndsWith(".manage", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Every_replaced_code_maps_to_codes_that_exist()
    {
        var codes = Permissions.All.Concat(FlightPermissions.All).Select(p => p.Code).ToHashSet();
        foreach (var (old, replacements) in Permissions.Replaced.Concat(FlightPermissions.Replaced))
        {
            Assert.DoesNotContain(old, codes);
            Assert.All(replacements, r => Assert.Contains(r, codes));
        }
    }
}
