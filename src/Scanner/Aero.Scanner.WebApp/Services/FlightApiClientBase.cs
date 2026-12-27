using System.Web;

namespace Aero.Scanner.WebApp.Services;

public abstract class FlightApiClientBase<TDto>(HttpClient client, string path, ILogger logger)
{
    public async Task<IReadOnlyList<TDto>> GetFlightsAsync(
        bool includeAll = false,
        DateTime? from = null,
        DateTime? to = null,
        CancellationToken ct = default)
    {
        try
        {
            var url = BuildUrl(path, includeAll, from, to);
            var result = await client.GetFromJsonAsync<List<TDto>>(url, ct);
            return result ?? [];
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to load flights from {Path}", path);
            return [];
        }
    }

    private static string BuildUrl(string base_, bool includeAll, DateTime? from, DateTime? to)
    {
        var qs = HttpUtility.ParseQueryString(string.Empty);
        if (includeAll) qs["includeAll"] = "true";
        if (from.HasValue) qs["from"] = from.Value.ToString("yyyy-MM-dd");
        if (to.HasValue) qs["to"] = to.Value.ToString("yyyy-MM-dd");
        var query = qs.ToString();
        return string.IsNullOrEmpty(query) ? base_ : $"{base_}?{query}";
    }
}
