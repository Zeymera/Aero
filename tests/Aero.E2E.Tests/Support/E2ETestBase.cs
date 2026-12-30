namespace Aero.E2E.Tests.Support;

/// <summary>
/// Base class of every browser test: a fresh browser context and page per test, and a screenshot in the results folder when
/// the test fails. Derive from it, take <see cref="BrowserFixture"/> in the constructor and pass it on.
/// </summary>
public abstract class E2ETestBase(BrowserFixture browser) : IAsyncLifetime
{
    /// <summary>How long a locator waits before a test fails. Blazor re-renders asynchronously, so this is generous.</summary>
    protected static readonly float DefaultTimeoutMs = 15_000;

    /// <summary>The shared browser, for a test that needs a second context (another user at the same time).</summary>
    protected IBrowser Browser => browser.Browser;

    protected IBrowserContext Context { get; private set; } = null!;

    protected IPage Page { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        if (!E2EEnvironment.Enabled)
            return;

        Context = await browser.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = 1600, Height = 1000 },
            Locale = "en-US",
        });
        Context.SetDefaultTimeout(DefaultTimeoutMs);
        Context.SetDefaultNavigationTimeout(60_000);
        Page = await Context.NewPageAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (Page is null)
            return;

        try
        {
            if (TestContext.Current.TestState?.Result == TestResult.Failed)
                await SaveFailureScreenshotAsync();
        }
        finally
        {
            await Context.CloseAsync();
        }
    }

    private async Task SaveFailureScreenshotAsync()
    {
        try
        {
            Directory.CreateDirectory(E2EEnvironment.ResultsDirectory);
            var name = string.Concat((TestContext.Current.Test?.TestDisplayName ?? "test").Select(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '_'));
            var path = Path.Combine(E2EEnvironment.ResultsDirectory, $"{name}.png");
            await Page.ScreenshotAsync(new PageScreenshotOptions { Path = path, FullPage = true });
            TestContext.Current.SendDiagnosticMessage($"Screenshot of the failed test: {path}");
        }
        catch (PlaywrightException)
        {
            // The page is already gone; the test failure itself is what matters.
        }
    }
}
