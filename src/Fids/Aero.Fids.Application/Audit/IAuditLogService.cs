namespace Aero.Fids.Application.Audit;

/// <summary>Read-only access to the audit tables of the FIDS database. Nothing here writes.</summary>
public interface IAuditLogService
{
    /// <summary>The audit tables of the model, grouped by schema (identity, metadata, ops) and then by name.</summary>
    IReadOnlyList<AuditTableInfo> Tables();

    /// <summary>
    /// One page of one audit table, newest first. Dates of the query are days at the airport's time zone.
    /// Throws <see cref="Aero.Fids.Domain.FidsValidationException"/> for an unknown table, action or key.
    /// </summary>
    Task<AuditLogPage> SearchAsync(AuditLogQuery query, string tenantTimeZoneId, CancellationToken ct);
}
