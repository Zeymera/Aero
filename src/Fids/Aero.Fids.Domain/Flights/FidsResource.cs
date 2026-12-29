namespace Aero.Fids.Domain.Flights;

/// <summary>
/// One resource of a flight. The check-in class fields belong to counters: <see cref="CheckinClassCode"/> is what Flight sent, or after the reference
/// data is applied the default class when none was sent (<see cref="CheckinClassDefaulted"/> is then true, so a later change of the default is followed).
/// <see cref="CheckinClassDescription"/> comes from the check-in class list and stays null for a code that is not in it.
/// </summary>
public sealed record FidsResource(string Kind, string Code, string? Status, string? ExternalStatus, string? DisplayCode = null,
    string? CheckinClassCode = null, string? CheckinClassDescription = null, bool CheckinClassDefaulted = false);
