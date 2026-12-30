namespace Aero.Flight.Domain.Ops.Resources;

public sealed class OpsCounter : ResourceBase
{
    public string? CounterClassCode { get; private set; }

    private OpsCounter() { }

    private OpsCounter(long flightId, string? code) : base(flightId, code) { }

    public static OpsCounter Create(long flightId, string? code = null) => new(flightId, code);

    public void UpdateCounterClass(string? counterClassCode) => CounterClassCode = counterClassCode;
}
