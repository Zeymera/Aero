using Aero.Scanner.Contracts.Dtos;

namespace Aero.Scanner.WebApp.Services;

public sealed class DepartureFlightApiClient(HttpClient client, ILogger<DepartureFlightApiClient> logger)
    : FlightApiClientBase<DepartureFlightDto>(client, "/api/departure/flights", logger);
