[assembly: AssemblyFixture(typeof(Aero.E2E.Tests.Support.BrowserFixture))]

namespace Aero.E2E.Tests.Support;

/// <summary>One Chromium for the whole test run; every test gets its own isolated context (cookies, storage) from it.</summary>
public sealed class BrowserFixture : IAsyncLifetime
{
    private IPlaywright? _playwright;

    public IBrowser Browser { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        // Nothing to start while the tests are skipped (no stack).
        if (!E2EEnvironment.Enabled)
            return;

        _playwright = await Playwright.CreateAsync();
        Browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = !E2EEnvironment.Headed });
    }

    public async ValueTask DisposeAsync()
    {
        if (Browser is not null)
            await Browser.CloseAsync();
        _playwright?.Dispose();
    }
}
