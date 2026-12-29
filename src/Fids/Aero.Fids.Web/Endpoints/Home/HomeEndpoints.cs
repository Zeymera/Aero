namespace Aero.Fids.Web.Endpoints.Home;

// There is no Home page; the site root sends the user to the first menu entry. A redirect result is returned
// instead of NavigationManager.NavigateTo from a component, which signals through NavigationException.
public static class HomeEndpoints
{
    public const string StartPage = "/admin/display-clients";

    public static IEndpointRouteBuilder MapHomeEndpoints(this IEndpointRouteBuilder app)
    {
        // Anonymous requests are challenged by the cookie scheme: login?ReturnUrl=<path base>/ , and the sign-in sends them back here.
        app.MapGet("/", (HttpContext ctx) => Results.Redirect(ctx.Request.PathBase + StartPage)).RequireAuthorization();
        return app;
    }
}
