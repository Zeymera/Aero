using Aero.Scanner.Contracts.Dtos;

namespace Aero.Scanner.WebApp.Services;

public sealed class ArrivalFlightApiClient(HttpClient client)
    : FlightApiClientBase<ArrivalFlightDto>(client, "/api/arrival/flights");
