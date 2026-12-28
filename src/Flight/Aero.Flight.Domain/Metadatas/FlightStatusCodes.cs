namespace Aero.Flight.Domain.Metadatas;

// Well-known FlightStatus codes referenced directly in code (the status policy, cancellation, the default/seed
// status, the "has this flight already left the gate" check and the final invoiced status).
// A test checks that every code here is in flight_status.csv.
public static class FlightStatusCodes
{
    public const string Scheduled = "SKD";
    public const string Estimated = "EST";
    public const string Airborne = "AIR";
    public const string Landed = "LND";
    public const string OnBlock = "ONB";
    public const string OffBlock = "OFB";
    public const string Completed = "COM";
    public const string Cancelled = "CNL";
    public const string Diverted = "DIV";
    public const string Invoiced = "INV";
}
