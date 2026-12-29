using System.Net;
using System.Security.Claims;
using Aero.Fids.Web.Endpoints.Home;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aero.Fids.Tests;

/// <summary>The site root of the FIDS host: it redirects on the server and keeps the login flow.</summary>
public class HomeEndpointTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(WebApplication App, HttpClient Client)> StartAsync(string pathBase = "")
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddAuthorization();
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(o => o.LoginPath = "/login");
        var app = builder.Build();
        if (pathBase.Length > 0) app.UsePathBase(pathBase);
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        // Stands in for the sign-in form: issues the cookie.
        app.MapGet("/test-signin", async (HttpContext ctx) =>
            await ctx.SignInAsync(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "u")], "cookie")))).AllowAnonymous();
        app.MapHomeEndpoints();
        await app.StartAsync(Ct);
        var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = true };
        return (app, new HttpClient(handler) { BaseAddress = new Uri(app.Urls.First()) });
    }

    [Fact]
    public async Task Anonymous_root_is_sent_to_login_with_a_way_back()
    {
        var (app, client) = await StartAsync();
        await using var _ = app;
        using var _c = client;

        var response = await client.GetAsync("/", Ct);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/login", response.Headers.Location!.AbsolutePath.TrimEnd('/'));
        Assert.Contains("ReturnUrl=%2F", response.Headers.Location.Query, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Signed_in_root_redirects_to_the_first_menu_entry()
    {
        var (app, client) = await StartAsync();
        await using var _ = app;
        using var _c = client;
        await client.GetAsync("/test-signin", Ct);

        var response = await client.GetAsync("/", Ct);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(HomeEndpoints.StartPage, response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Redirect_keeps_the_path_base()
    {
        var (app, client) = await StartAsync("/fids");
        await using var _ = app;
        using var _c = client;
        await client.GetAsync("/fids/test-signin", Ct);

        var response = await client.GetAsync("/fids/", Ct);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/fids" + HomeEndpoints.StartPage, response.Headers.Location!.OriginalString);
    }
}
