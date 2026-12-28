namespace Aero.Fids.Contracts.Responses;

/// <summary>
/// One flight type and whether FIDS requests its flights. <see cref="Saved"/> is false for a type that has no row yet: its
/// <see cref="Requested"/> is the default (requested when the category is P).
/// </summary>
public sealed record FlightTypeMappingResponse(string Code, string? Name, string? Category, bool Requested, bool Saved);
