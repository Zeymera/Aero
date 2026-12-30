using System.Runtime.CompilerServices;
using Aero.E2E.Tests.Flight;

namespace Aero.E2E.Tests.Support;

/// <summary>
/// A freshly started stack is slow on its first requests (JIT, EF models, the metadata caches), slower still when the machine is busy.
/// The script runs this "test" once, with generous timeouts, before the real run, so the real tests do not time out on cold starts.
/// It is skipped in every other run (it only runs when the script sets AERO_E2E_WARMUP).
/// </summary>
public sealed class WarmUpTests(BrowserFixture browser) : E2ETestBase(browser)
{
    private static readonly float _timeoutMs = 180_000;

    [WarmUpFact]
    public async Task Warm_up_the_stack()
    {
        Context.SetDefaultTimeout(_timeoutMs);
        Context.SetDefaultNavigationTimeout(_timeoutMs);

        var flight = await FlightApi.CreateArrivalAsync();

        await new LoginPage(Page, E2EEnvironment.FlightWebUrl).LoginAsync(E2EEnvironment.FlightAdmin);
        await new CreateFlightPage(Page).GotoAsync();
        await new FlightsListPage(Page).GotoAsync();
        await new FlightDetailPage(Page).GotoAsync("arrival", flight.Id);

        // Another user, another permission set.
        var viewer = await Browser.NewContextAsync();
        var viewerPage = await viewer.NewPageAsync();
        viewerPage.SetDefaultTimeout(_timeoutMs);
        await new LoginPage(viewerPage, E2EEnvironment.FlightWebUrl).LoginAsync(E2EEnvironment.FlightViewer);
        await viewer.CloseAsync();

        await new LoginPage(Page, E2EEnvironment.FidsWebUrl).LoginAsync(E2EEnvironment.FidsAdmin);
        await Page.GotoAsync($"{E2EEnvironment.FidsWebUrl}/admin/flights");
        await Page.WaitForBlazorAsync();
        await Page.GetByRole(AriaRole.Columnheader, new PageGetByRoleOptions { Name = "Airline code" }).WaitForAsync();
    }
}

/// <summary>Like E2EFact, and only when AERO_E2E_WARMUP is set.</summary>
public sealed class WarmUpFactAttribute : FactAttribute
{
    public WarmUpFactAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (!E2EEnvironment.Enabled || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AERO_E2E_WARMUP")))
            Skip = "Warm-up: only run by scripts/e2e/run-e2e.ps1.";
    }
}
