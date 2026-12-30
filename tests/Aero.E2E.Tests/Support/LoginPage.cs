namespace Aero.E2E.Tests.Support;

/// <summary>
/// The sign-in page of Flight Web and of FIDS Web (they share the same form). The form posts to the server, but the page is
/// prerendered and then taken over by the Blazor circuit, which redraws the inputs: text typed before that is lost and the browser
/// then refuses to submit the empty required fields without any error. So <see cref="GotoAsync"/> waits for the circuit.
/// </summary>
public sealed class LoginPage(IPage page, string baseUrl)
{
    public ILocator Username => page.Locator("#login-username");

    public ILocator Password => page.Locator("#login-password");

    public ILocator SubmitButton => page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign In" });

    /// <summary>The red banner above the form after a failed sign-in.</summary>
    public ILocator ErrorAlert => page.Locator(".mud-alert");

    public async Task GotoAsync()
    {
        await page.GotoAsync($"{baseUrl.TrimEnd('/')}/login");
        await page.WaitForBlazorAsync();
    }

    /// <summary>Fills the form and submits it, without checking the outcome (use it for wrong passwords too).</summary>
    public async Task SubmitAsync(Credentials credentials)
    {
        // The tenant box is only shown when there is more than one tenant to choose from.
        var tenant = page.Locator("#login-tenant");
        if (await tenant.CountAsync() > 0)
            await tenant.FillAsync(E2EEnvironment.Tenant);

        await Username.FillAsync(credentials.Username);
        await Password.FillAsync(credentials.Password);
        await SubmitButton.ClickAsync();
    }

    /// <summary>Opens the page, signs in and waits until the app has left the login page.</summary>
    public async Task LoginAsync(Credentials credentials)
    {
        await GotoAsync();
        await SubmitAsync(credentials);
        await page.WaitForURLAsync(url => !url.Contains("/login", StringComparison.OrdinalIgnoreCase));
    }
}
