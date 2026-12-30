namespace Aero.Fids.Application.Audit;

/// <summary>One audit table.</summary>
/// <param name="Name">The table (and type) name, such as DisplayClientAudit.</param>
/// <param name="DisplayName">A friendly name for lists.</param>
/// <param name="Schema">The schema of the audited table: identity, metadata or ops.</param>
/// <param name="KeyFields">The primary key fields of the audited table, in the order of the key.</param>
public sealed record AuditTableInfo(string Name, string DisplayName, string Schema, IReadOnlyList<string> KeyFields);

/// <summary>
/// What to read. <paramref name="From"/> and <paramref name="To"/> are calendar days at the airport, both included.
/// <paramref name="RecordKey"/> is the key of the changed record: a plain value for a table with a one-field key
/// (<c>42</c>, <c>Display.Language</c>), or the key as JSON (<c>{"UserId":1,"RoleName":"Admin"}</c>).
/// <paramref name="Page"/> counts from 0.
/// </summary>
public sealed record AuditLogQuery(
    string Table,
    string? RecordKey = null,
    string? User = null,
    string? Action = null,
    DateOnly? From = null,
    DateOnly? To = null,
    int Page = 0,
    int PageSize = AuditLogQuery.DefaultPageSize)
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;
}

/// <summary>A field of a Modified row.</summary>
public sealed record AuditFieldChange(string Field, string? Old, string? New);

/// <summary>A field of an Added or Deleted row (or any value that is not an old/new pair).</summary>
public sealed record AuditFieldValue(string Field, string? Value);

/// <summary>One audit row with its snapshot read. The time is UTC; show it at the airport.</summary>
public sealed record AuditLogRow(
    long Id,
    string Action,
    DateTimeOffset Timestamp,
    string CreatedBy,
    string PrimaryKey,
    IReadOnlyList<AuditFieldChange> Changes,
    IReadOnlyList<AuditFieldValue> Values);

public sealed record AuditLogPage(int Total, int Page, int PageSize, IReadOnlyList<AuditLogRow> Rows);
