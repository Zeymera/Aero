using Aero.Flight.Domain.Identity;
using Aero.Flight.Domain.Metadatas;

namespace Aero.Flight.Web.Services.Flights;

// The statuses a screen offers for one flight: only those FlightStatusPolicy lets this user pick, nothing greyed out.
public static class FlightStatusChoices
{
    public static StatusRights RightsOf(IReadOnlySet<string> permissions) =>
        new(permissions.Contains(FlightPermissions.FlightInvoice), permissions.Contains(FlightPermissions.FlightInvoiceReverse));

    // The current status is included so the box keeps showing it.
    public static IReadOnlyList<string> Codes(bool isArrival, string? current, IReadOnlySet<string> permissions) =>
        FlightStatusPolicy.Offered(isArrival, current, RightsOf(permissions));
}
