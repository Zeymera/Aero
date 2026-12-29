namespace Aero.Fids.Contracts.Requests;

// ScreenDesignId: the tenant's screen design this client shows; null for the tenant's default for its type.
// Language: the language of its screens (the code of one of the airport's languages); null for the tenant's default language.
// GroupId: the one display client group this client belongs to. Null puts a new client in the root group and leaves an existing client where it is.
public sealed record DisplayClientRequest(
    string Name, string Type, string? ResourceCode, string? Location, int ScreenCount = 1, bool IsActive = true, long? ScreenDesignId = null, string? Language = null,
    long? GroupId = null);
