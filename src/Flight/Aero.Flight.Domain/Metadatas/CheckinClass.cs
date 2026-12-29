using Aero.Shared.Domain;
namespace Aero.Flight.Domain.Metadatas;

// Read-only reference list: seeded from a CSV, no create/update/delete in the application.
public sealed class CheckinClass : AuditBase<string>
{
    public string Description { get; private set; } = string.Empty;
    public int SortOrder { get; private set; }
    public bool IsActive { get; private set; } = true;
    // Exactly one row is the default (unique filtered index); the Add Counter dialog preselects it.
    public bool IsDefault { get; private set; }

    private CheckinClass() { }

    private CheckinClass(string code, string description, int sortOrder, bool isDefault)
    {
        SetId(code);
        Description = description;
        SortOrder = sortOrder;
        IsDefault = isDefault;
    }

    public static CheckinClass Create(string code, string description, int sortOrder = 0, bool isDefault = false) =>
        new(code, description, sortOrder, isDefault);
}
