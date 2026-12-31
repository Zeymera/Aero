using System.Text.RegularExpressions;

namespace Aero.E2E.Tests.Flight;

/// <summary>Browser tests of Flight Web. Each test signs in itself, in a fresh browser context.</summary>
public sealed class FlightWebTests(BrowserFixture browser) : E2ETestBase(browser)
{
    private LoginPage Login => new(Page, E2EEnvironment.FlightWebUrl);

    [E2EFact]
    public async Task Admin_can_log_in()
    {
        await Login.LoginAsync(E2EEnvironment.FlightAdmin);
        await Page.WaitForBlazorAsync();

        await Expect(Page.GetByRole(AriaRole.Heading, new PageGetByRoleOptions { Name = "Ops Desk" })).ToBeVisibleAsync();
    }

    [E2EFact]
    public async Task Wrong_password_shows_an_error_and_keeps_the_username()
    {
        var admin = E2EEnvironment.FlightAdmin;
        await Login.GotoAsync();
        await Login.SubmitAsync(admin with { Password = admin.Password + "-wrong" });

        await Expect(Login.ErrorAlert).ToContainTextAsync("Invalid username or password.");
        await Expect(Page).ToHaveURLAsync(new Regex("/login"));
        await Expect(Login.Username).ToHaveValueAsync(admin.Username);
        await Expect(Login.Password).ToHaveValueAsync("");
    }

    [E2EFact]
    public async Task View_only_user_has_no_controls_to_create_save_or_delete()
    {
        var flight = await FlightApi.CreateArrivalAsync();
        await Login.LoginAsync(E2EEnvironment.FlightViewer);

        // The list: no "+" and no import button.
        var list = new FlightsListPage(Page);
        await list.GotoAsync();
        await Expect(list.CreateLink).ToHaveCountAsync(0);
        await Expect(list.ImportButton).ToHaveCountAsync(0);

        // The create form refuses the user.
        await Page.GotoAsync($"{E2EEnvironment.FlightWebUrl}/flights/new");
        await Expect(Page.GetByText("You do not have access.")).ToBeVisibleAsync();
        await Expect(Page.GetByText("Core Identifiers")).ToHaveCountAsync(0);

        // A flight can be looked at, but Save and Delete are switched off and the panel says so.
        var detail = new FlightDetailPage(Page);
        await detail.GotoAsync("arrival", flight.Id);
        await Expect(Page.GetByText("You can view this flight but not change it.")).ToBeVisibleAsync();
        await Expect(detail.SaveButton).ToBeDisabledAsync();
        await Expect(detail.DeleteButton).ToBeDisabledAsync();
    }

    [E2EFact]
    public async Task Flight_number_with_a_one_character_code_is_rejected()
    {
        await Login.LoginAsync(E2EEnvironment.FlightAdmin);
        var create = new CreateFlightPage(Page);
        await create.GotoAsync();

        await create.FlightNumber.FillAsync("Y 75201");
        await create.FlightNumber.PressAsync("Tab");

        await Expect(Page.GetByText("The code portion must be 2 to 3 characters.")).ToBeVisibleAsync();
        await create.SaveButton.ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex("/flights/new"));
    }

    [E2EFact]
    public async Task Admin_can_create_an_arrival()
    {
        var flightNumber = FlightApi.NewFlightNumber();
        await Login.LoginAsync(E2EEnvironment.FlightAdmin);
        var create = new CreateFlightPage(Page);
        await create.GotoAsync();

        await create.FillArrivalAsync(flightNumber, "12:00");
        await create.SaveButton.ClickAsync();

        await Expect(Page).ToHaveURLAsync(new Regex("/flights$"));
        var row = Page.GetByRole(AriaRole.Row).Filter(new LocatorFilterOptions { HasText = flightNumber });
        await Expect(row).ToBeVisibleAsync();
        await Expect(row).ToContainTextAsync("12:00");
    }

    [E2EFact]
    public async Task On_block_time_alone_is_saved_with_the_flight_date_and_can_be_cleared()
    {
        var flight = await FlightApi.CreateArrivalAsync();
        await Login.LoginAsync(E2EEnvironment.FlightAdmin);
        var detail = new FlightDetailPage(Page);
        await detail.GotoAsync("arrival", flight.Id);

        // Only the time: the date is filled in with the flight date.
        await detail.OnBlockTime.FillAsync("10:30");
        await detail.OnBlockTime.PressAsync("Tab");
        await detail.SaveAsync();

        await Page.ReloadAsync();
        await Page.WaitForBlazorAsync();
        await detail.OnBlockTime.WaitForAsync();
        var flightDate = await detail.FlightDate.InputValueAsync();
        await Expect(detail.OnBlockTime).ToHaveValueAsync("10:30");
        await Expect(detail.OnBlockDate).ToHaveValueAsync(flightDate);

        // The X button clears date and time together.
        await detail.ClearOnBlockButton.ClickAsync();
        await detail.SaveAsync();

        await Page.ReloadAsync();
        await Page.WaitForBlazorAsync();
        await detail.OnBlockTime.WaitForAsync();
        await Expect(detail.OnBlockTime).ToHaveValueAsync("");
        await Expect(detail.OnBlockDate).ToHaveValueAsync("");
    }

    [E2EFact]
    public async Task On_block_time_earlier_than_now_is_saved_when_the_flight_date_is_tomorrow()
    {
        // Flight date tomorrow; the time is 30 minutes ago, so it is today's time and must not be refused as "in the future".
        var flight = await FlightApi.CreateArrivalAsync(utcHour: 12, dayOffset: 1);
        var earlier = DateTime.UtcNow.AddMinutes(-30);
        var time = earlier.ToString("HH:mm");
        var expectedDate = earlier.Date;

        await Login.LoginAsync(E2EEnvironment.FlightAdmin);
        var detail = new FlightDetailPage(Page);
        await detail.GotoAsync("arrival", flight.Id);

        await detail.OnBlockTime.FillAsync(time);
        await detail.OnBlockTime.PressAsync("Tab");
        await detail.SaveAsync();
        await Expect(Page.GetByText("cannot be in the future")).ToHaveCountAsync(0);

        await Page.ReloadAsync();
        await Page.WaitForBlazorAsync();
        await detail.OnBlockTime.WaitForAsync();
        await Expect(detail.OnBlockTime).ToHaveValueAsync(time);
        var shown = await detail.OnBlockDate.InputValueAsync();
        Assert.NotEqual(await detail.FlightDate.InputValueAsync(), shown);
        Assert.Equal(expectedDate.ToString("dd/MM/yyyy"), shown);

        // Headed run for a person watching: keep the result on screen for a few seconds.
        if (E2EEnvironment.Headed)
            await Page.WaitForTimeoutAsync(5000);
    }

    private static IPageAssertions Expect(IPage page) => Assertions.Expect(page);

    private static ILocatorAssertions Expect(ILocator locator) => Assertions.Expect(locator);
}

