namespace Aero.Scanner.Domain.Aggregates.Bags;

/// <summary>
/// The flight a baggage message is about, kept on a passenger while that flight is not in the BRS. <paramref name="FlightNumber"/> is the
/// canonical number, <paramref name="IataDate"/> the ddMMM text of the message and <paramref name="Day"/> the full date when the parser
/// could work it out. An owned type: its columns are on the passenger table and all null once the passenger is linked.
/// </summary>
public sealed record PendingFlightKey(string AirlineCode, string FlightNumber, string IataDate, DateOnly? Day);
