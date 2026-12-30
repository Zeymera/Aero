namespace Aero.E2E.Tests.Fids;

/// <summary>
/// Browser tests of FIDS Web. This file is the template for new FIDS tests: copy a test, change the page and the assertions.
/// See docs/e2e-tests.md.
/// </summary>
public sealed class FidsWebTests(BrowserFixture browser) : E2ETestBase(browser)
{
    // FIDS has its own users and its own sign-in; the login form is the same as Flight Web's.
    private LoginPage Login => new(Page, E2EEnvironment.FidsWebUrl);

    [E2EFact]
    public async Task Admin_can_log_in()
    {
        await Login.LoginAsync(E2EEnvironment.FidsAdmin);

        await Assertions.Expect(Page).Not.ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/login"));
    }

    [E2EFact]
    public async Task Admin_flights_page_lists_a_flight_created_in_Flight()
    {
        // Needs: a flight in Flight. FIDS learns about it over RabbitMQ, so it appears a little later.
        var flight = await FlightApi.CreateArrivalAsync();
        await Login.LoginAsync(E2EEnvironment.FidsAdmin);

        await Page.GotoAsync($"{E2EEnvironment.FidsWebUrl}/admin/flights");
        await Page.WaitForBlazorAsync();

        // The column is part of the grid.
        await Assertions.Expect(Page.GetByRole(AriaRole.Columnheader, new PageGetByRoleOptions { Name = "Airline code" })).ToBeVisibleAsync();

        // Wait for the data to arrive (the page shows what the boards hold now; the refresh button re-reads it).
        var row = Page.GetByRole(AriaRole.Row).Filter(new LocatorFilterOptions { HasText = flight.FlightNumber });
        for (var attempt = 0; attempt < 30 && await row.CountAsync() == 0; attempt++)
        {
            await Page.WaitForTimeoutAsync(2000);
            await Page.Locator("button.mud-icon-button:has(path[d^='M17.65 6.35'])").First.ClickAsync();
        }

        await Assertions.Expect(row).ToBeVisibleAsync();
        await Assertions.Expect(row).ToContainTextAsync("THY");
    }

    [E2EFact]
    public async Task Admin_can_open_the_field_mappings_page()
    {
        await Login.LoginAsync(E2EEnvironment.FidsAdmin);

        await Page.GotoAsync($"{E2EEnvironment.FidsWebUrl}/admin/field-mappings");
        await Page.WaitForBlazorAsync();

        await Assertions.Expect(Page.GetByRole(AriaRole.Heading, new PageGetByRoleOptions { Name = "Field Mappings" })).ToBeVisibleAsync();
    }
}
