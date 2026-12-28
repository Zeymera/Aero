using System.Security.Claims;
using Aero.Flight.Application.OpsFlights.Commands;
using Aero.Flight.Domain.Identity;
using Aero.Flight.Domain.Metadatas;
using Aero.Shared.Application.Services;

namespace Aero.Flight.Api.Infrastructure;

// The billing rights of the request's user, read from the permissions of their roles like every other permission check.
public sealed class HttpStatusRightsProvider(IHttpContextAccessor httpContext, IUserPermissionService permissions) : IStatusRightsProvider
{
    private StatusRights? _rights;

    public async Task<StatusRights> GetAsync(CancellationToken ct)
    {
        if (_rights is { } known)
            return known;

        var roles = httpContext.HttpContext?.User.FindAll(ClaimTypes.Role).Select(c => c.Value).ToList() ?? [];
        if (roles.Count == 0)
            return StatusRights.None;

        var granted = await permissions.GetPermissionsAsync(roles, ct);
        _rights = new StatusRights(granted.Contains(FlightPermissions.FlightInvoice), granted.Contains(FlightPermissions.FlightInvoiceReverse));
        return _rights.Value;
    }
}
