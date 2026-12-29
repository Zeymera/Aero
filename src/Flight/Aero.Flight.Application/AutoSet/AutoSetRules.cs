using Aero.Flight.Domain.Ops;

namespace Aero.Flight.Application.AutoSet;

public static class AutoSetRules
{
    // On block without touchdown: touchdown is on block minus N. A touchdown that is already set is never changed.
    public static bool FillTouchdown(ArrivalFlight flight, AutoSetSettings settings)
    {
        if (!settings.AutoTouchdown || flight.TouchDown is not null || flight.OnBlock is not { } onBlock)
            return false;

        flight.RecordTouchDown(onBlock.AddMinutes(-settings.ArrivalTouchdownBeforeOnBlockMinutes));
        return true;
    }
}
