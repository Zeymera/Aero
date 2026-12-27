namespace Aero.Flight.Web.Services.Identity;

public interface IPermissionsClient
{
    Task<IReadOnlySet<string>> GetMineAsync(CancellationToken ct = default);
}

public sealed class PermissionsClient(HttpClient httpClient, IHttpContextAccessor httpContextAccessor)
    : ApiClientBase(httpClient, httpContextAccessor), IPermissionsClient
{
    public async Task<IReadOnlySet<string>> GetMineAsync(CancellationToken ct = default)
        => (await GetListAsync<string>("/api/me/permissions", ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
}

public static class PermissionsClientExtensions
{
    public static async Task<IReadOnlySet<string>> GetMineOrNoneAsync(this IPermissionsClient client, CancellationToken ct = default, ILogger? logger = null)
    {
        try
        {
            return await client.GetMineAsync(ct);
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Could not load the current user's permissions; treating them as none.");
            return new HashSet<string>();
        }
    }
}
