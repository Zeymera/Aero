using Aero.Fids.Application.DisplayClients;
using Aero.Fids.Contracts.Requests;
using Aero.Fids.Domain;

namespace Aero.Fids.Web.Endpoints.DisplayClients;

public static class DisplayClientGroupEndpoints
{
    public static IEndpointRouteBuilder MapDisplayClientGroupEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/display-client-groups").RequireAuthorization(policy => policy.RequireRole(Domain.Identities.FidsRoles.Admin));

        group.MapGet("/", async (IDisplayClientGroupService service, CancellationToken ct) =>
            Results.Ok(await service.GetTreeAsync(ct)));

        group.MapPost("/", (CreateDisplayClientGroupRequest request, IDisplayClientGroupService service, CancellationToken ct) =>
            Guarded(async () =>
            {
                var created = await service.CreateAsync(request.Name, request.ParentId, ct);
                return Results.Created($"/api/display-client-groups/{created.Id}", created);
            }));

        group.MapPut("/{id:long}", (long id, RenameDisplayClientGroupRequest request, IDisplayClientGroupService service, CancellationToken ct) =>
            Guarded(async () => await service.RenameAsync(id, request.Name, ct) is { } renamed ? Results.Ok(renamed) : NotFound(id)));

        group.MapPut("/{id:long}/parent", (long id, MoveDisplayClientGroupRequest request, IDisplayClientGroupService service, CancellationToken ct) =>
            Guarded(async () => await service.MoveAsync(id, request.ParentId, ct) is { } moved ? Results.Ok(moved) : NotFound(id)));

        // What a delete would move, for the confirm dialog.
        group.MapGet("/{id:long}/delete-preview", (long id, IDisplayClientGroupService service, CancellationToken ct) =>
            Guarded(async () => await service.PreviewDeleteAsync(id, ct) is { } preview ? Results.Ok(preview) : NotFound(id)));

        group.MapDelete("/{id:long}", (long id, IDisplayClientGroupService service, CancellationToken ct) =>
            Guarded(async () => await service.DeleteAsync(id, ct) is { } result ? Results.Ok(result) : NotFound(id)));

        // A client is in exactly one group; this puts it in another.
        app.MapPut("/api/display-clients/{id:long}/group", (long id, MoveDisplayClientRequest request, IDisplayClientGroupService service, CancellationToken ct) =>
                Guarded(async () => await service.MoveClientAsync(id, request.GroupId, ct)
                    ? Results.NoContent()
                    : Results.NotFound(new { error = $"Display client {id} not found." })))
            .RequireAuthorization(policy => policy.RequireRole(Domain.Identities.FidsRoles.Admin));

        return app;
    }

    private static IResult NotFound(long id) => Results.NotFound(new { error = $"Display client group {id} not found." });

    private static async Task<IResult> Guarded(Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (FidsValidationException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
    }
}
