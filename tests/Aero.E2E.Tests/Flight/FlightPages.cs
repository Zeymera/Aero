using System.Text.RegularExpressions;

namespace Aero.E2E.Tests.Flight;

/// <summary>The Flights list (/flights).</summary>
public sealed class FlightsListPage(IPage page)
{
    /// <summary>The "+" button of the toolbar. Only users who may create flights get it.</summary>
    public ILocator CreateLink => page.Locator("a[href='/flights/new']");

    /// <summary>The CSV import button. Only users who may create flights get it.</summary>
    public ILocator ImportButton => page.Locator("#import-csv");

    public async Task GotoAsync()
    {
        await page.GotoAsync($"{E2EEnvironment.FlightWebUrl}/flights");
        await page.WaitForBlazorAsync();
        // The grid footer is drawn once the first load has finished, with or without rows.
        await page.GetByText(new Regex(@"\d+ total flight\(s\)")).WaitForAsync();
    }
}

/// <summary>The "Create New Flight" form (/flights/new).</summary>
public sealed class CreateFlightPage(IPage page)
{
    public ILocator FlightNumber => page.GetByLabel("Flight Number");

    public ILocator SaveButton => IconButtons.Save(page.Locator("main, .mud-main-content").First);

    public async Task GotoAsync()
    {
        await page.GotoAsync($"{E2EEnvironment.FlightWebUrl}/flights/new");
        await page.WaitForBlazorAsync();
        await page.GetByText("Core Identifiers").WaitForAsync();
    }

    /// <summary>Fills an arrival: carrier THY, from IST, previous LHR, scheduled at the given local time (HH:mm).</summary>
    public async Task FillArrivalAsync(string flightNumber, string time)
    {
        await FlightNumber.FillAsync(flightNumber);
        await PickAsync("Carrier", "THY");
        await page.GetByLabel("Scheduled Time (Local)").FillAsync(time);
        await PickAsync("Origin (IATA)", "IST");
        await PickAsync("Previous (IATA)", "LHR");
    }

    /// <summary>Picks a value in one of the searchable lists: type to narrow it, then click the row.</summary>
    private async Task PickAsync(string label, string code)
    {
        var box = page.GetByLabel(label, new PageGetByLabelOptions { Exact = true });
        await box.ClickAsync();
        await box.PressSequentiallyAsync(code);
        await page.Locator(".vcs-row", new PageLocatorOptions { HasText = code }).First.ClickAsync();
    }
}

/// <summary>
/// The flight detail page (/flights/arrival/{id}): the same edit panel as the drawer of the Flights list, as a page of its own.
/// </summary>
public sealed class FlightDetailPage(IPage page)
{
    public ILocator OnBlockDate => page.GetByLabel("On Block Date");

    public ILocator OnBlockTime => page.GetByLabel("On Block Time");

    public ILocator FlightDate => page.GetByLabel("Flight Date");

    public ILocator ClearOnBlockButton => page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Clear on block" });

    public ILocator SaveButton => IconButtons.Save(page.Locator(".mud-main-content"));

    public ILocator DeleteButton => IconButtons.Delete(page.Locator(".mud-main-content"));

    public async Task GotoAsync(string direction, long id)
    {
        await page.GotoAsync($"{E2EEnvironment.FlightWebUrl}/flights/{direction}/{id}");
        await page.WaitForBlazorAsync();
        await page.GetByText($"{char.ToUpperInvariant(direction[0])}{direction[1..]} flight #{id}").WaitForAsync();
    }

    public async Task SaveAsync()
    {
        await SaveButton.ClickAsync();
        await page.GetByText(new Regex(@"Flight .* saved\.")).WaitForAsync();
    }
}

/// <summary>
/// The icon-only buttons have no text and no accessible name, so they are found by the drawing of their icon (the path of the
/// MudBlazor Material icon). If a button gets an aria-label or a test id later, use that instead.
/// </summary>
public static class IconButtons
{
    public static ILocator Save(ILocator scope) => scope.Locator("button.mud-icon-button:has(path[d^='M17 3H5c-1.11'])");

    public static ILocator Delete(ILocator scope) => scope.Locator("button.mud-icon-button:has(path[d^='M6 19c0 1.1.9 2'])");
}
