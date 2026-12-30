namespace Aero.Flight.Web.Services;

public sealed class NavDrawerState
{
    public event Action? CloseRequested;

    public void RequestClose() => CloseRequested?.Invoke();
}
