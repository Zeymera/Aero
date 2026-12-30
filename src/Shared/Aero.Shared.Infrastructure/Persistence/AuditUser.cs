using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace Aero.Shared.Infrastructure.Persistence;

/// <summary>Who audit fields and audit rows name: the request's user, or "system" for background work.</summary>
public static class AuditUser
{
    // Set by a host whose calls do not run inside an HTTP request that has the user, such as a Blazor Server circuit
    // (IHttpContextAccessor.HttpContext is not reliable there). It flows with the async call, like HttpContext does.
    private static readonly AsyncLocal<string?> _ambient = new();

    /// <summary>
    /// Makes <paramref name="name"/> the audit user for the work that runs inside the current async flow, until the
    /// returned value is disposed. A null or empty name leaves the HTTP request (or "system") in charge.
    /// </summary>
    public static IDisposable Use(string? name)
    {
        var previous = _ambient.Value;
        _ambient.Value = string.IsNullOrWhiteSpace(name) ? null : name;
        return new Restore(previous);
    }

    /// <summary>The name a signed-in principal is audited under, or null when it has none.</summary>
    public static string? NameOf(ClaimsPrincipal? user) =>
        user?.FindFirst(ClaimTypes.Name)?.Value
        ?? user?.FindFirst("unique_name")?.Value;

    public static string Name(HttpContext? context) =>
        _ambient.Value
        ?? NameOf(context?.User)
        ?? "system";

    private sealed class Restore(string? previous) : IDisposable
    {
        public void Dispose() => _ambient.Value = previous;
    }
}
