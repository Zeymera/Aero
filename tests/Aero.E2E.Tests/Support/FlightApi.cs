using System.Net.Http.Headers;
using System.Text.Json;

namespace Aero.E2E.Tests.Support;

/// <summary>
/// Creates test data through the Flight API (via the gateway), so a test that is about something else does not have to click
/// through the "create flight" form first. Use the browser for what the test is about, this for what it needs.
/// </summary>
public static class FlightApi
{

    /// <summary>A flight number nobody used in this stack yet ("TK 4831"). Flight number + date must be unique per direction.</summary>
    public static string NewFlightNumber(string prefix = "TK") => $"{prefix} {Random.Shared.Next(1000, 9999)}";

    /// <summary>Creates an arrival of Turkish Airlines (THY) from Istanbul scheduled at the given UTC hour, today or dayOffset days later. Returns its id and number.</summary>
    public static async Task<CreatedFlight> CreateArrivalAsync(string? flightNumber = null, int utcHour = 12, int dayOffset = 0)
    {
        flightNumber ??= NewFlightNumber();
        using var http = new HttpClient { BaseAddress = new Uri(Environment.GetEnvironmentVariable("AERO_E2E_GATEWAY_URL")!) };

        var admin = E2EEnvironment.FlightAdmin;
        var tenantPath = $"/flight/{Uri.EscapeDataString(E2EEnvironment.Tenant)}/api";
        var login = await http.PostAsJsonAsync($"{tenantPath}/auth/login", new { username = admin.Username, password = admin.Password });
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("token").GetString();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // The tenant is in UTC (ZMA), so "today at 12:00 UTC" is the flight date of today.
        var sta = new DateTimeOffset(DateTime.UtcNow.Date.AddDays(dayOffset).AddHours(utcHour), TimeSpan.Zero);
        var response = await http.PostAsJsonAsync($"{tenantPath}/flights/arrivals",
            new { airlineCode = "THY", flightNumber, sta, originAirportCode = "IST", flightTypeCode = "J" });
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Creating the arrival {flightNumber} failed: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return new CreatedFlight(body.GetProperty("data").GetProperty("id").GetInt64(), flightNumber);
    }
}

public sealed record CreatedFlight(long Id, string FlightNumber);
