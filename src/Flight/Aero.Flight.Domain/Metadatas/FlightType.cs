namespace Aero.Flight.Domain.Metadatas;

public sealed class FlightType
{
    public string Code { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public string? DisplayCode { get; private set; }
    // One letter: P passenger, F freight and mail, O other. Consumers (FIDS) group and filter on it.
    public string Category { get; private set; } = "P";
    private FlightType() { }
}
