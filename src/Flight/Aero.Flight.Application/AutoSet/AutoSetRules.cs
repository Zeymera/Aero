using Aero.Flight.Domain.Ops;

namespace Aero.Flight.Application.SmallAirport;

public static class SmallAirportRules
{
    // On block without touchdown: touchdown is on block minus N. A touchdown that is already set is never changed.
    public static bool FillTouchdown(ArrivalFlight flight, SmallAirportSettings settings)
    {
        if (!settings.AutoTouchdown || flight.TouchDown is not null || flight.OnBlock is not { } onBlock)
            return false;

        flight.RecordTouchDown(onBlock.AddMinutes(-settings.ArrivalTouchdownBeforeOnBlockMinutes));
        return true;
    }
}
