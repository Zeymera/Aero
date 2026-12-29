namespace Aero.Flight.Contracts.Responses.Metadatas;

public sealed record CheckinClassResponse(string Code, string Description, bool IsDefault, int SortOrder, bool IsActive);
