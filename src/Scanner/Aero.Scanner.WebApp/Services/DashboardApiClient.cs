using Aero.Scanner.Contracts.Dtos;

namespace Aero.Scanner.WebApp.Services;

public sealed class DashboardApiClient(HttpClient client, ILogger<DashboardApiClient>? logger = null)
{
    public async Task<DashboardSummaryDto?> GetSummaryAsync(CancellationToken ct = default)
    {
        try
        {
            return await client.GetFromJsonAsync<DashboardSummaryDto>("/api/dashboard/summary", ct);
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Failed to load the dashboard summary from the Scanner API.");
            return null;
        }
    }
}
