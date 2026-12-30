namespace Aero.Fids.Domain.Flights;

/// <summary>
/// One resource of a flight. The counter class fields belong to counters: <see cref="CounterClassCode"/> is what Flight sent, or after the reference
/// data is applied the default class when none was sent (<see cref="CounterClassDefaulted"/> is then true, so a later change of the default is followed).
/// <see cref="CounterClassDescription"/> comes from the counter class list and stays null for a code that is not in it.
/// </summary>
public sealed record FidsResource(string Kind, string Code, string? Status, string? ExternalStatus, string? DisplayCode = null,
    string? CounterClassCode = null, string? CounterClassDescription = null, bool CounterClassDefaulted = false);
