using Aero.Fids.Application.Persistence;
using Aero.Fids.Application.ReferenceData;
using Aero.Fids.Contracts.Responses;
using Aero.Fids.Domain;
using Aero.Fids.Domain.Flights;
using Aero.Shared.Application.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Aero.Fids.Application.FlightTypeMappings;

public sealed class FlightTypeMappingService(
    IFidsDbContext db, IFlightTypeMappingRegistry registry, IReferenceDataStore referenceData, ITenantContext tenant)
    : IFlightTypeMappingService
{
    public async Task<IReadOnlyList<FlightTypeMappingResponse>> ListAsync(CancellationToken ct)
    {
        await referenceData.EnsureLoadedAsync(tenant.TenantId, ct);
        var rows = await db.FlightTypeMappingSet.AsNoTracking().ToListAsync(ct);
        return FlightTypeSelection.List(rows, referenceData.Get(tenant.TenantId).FlightTypes);
    }

    public async Task<FlightTypeMappingResponse> SetAsync(string code, string? name, string? category, bool requested, CancellationToken ct)
    {
        code = code?.Trim().ToUpperInvariant() ?? "";
        if (code.Length is 0 or > 10)
            throw new FidsValidationException("Code is required and at most 10 characters.");

        name = Clean(name, 100, "Name");
        category = Clean(category, 10, "Category")?.ToUpperInvariant();

        var existing = await db.FlightTypeMappingSet.FirstOrDefaultAsync(m => m.Code == code, ct);
        if (existing is null)
        {
            existing = FlightTypeMapping.Create(code, name, category, requested);
            db.FlightTypeMappingSet.Add(existing);
        }
        else
        {
            existing.Update(name, category, requested);
        }

        await db.SaveChangesAsync(ct);
        registry.Invalidate(tenant.TenantId);
        return new(existing.Code, existing.Name, existing.Category, existing.Requested, true);
    }

    public async Task<bool> DeleteAsync(string code, CancellationToken ct)
    {
        code = code?.Trim().ToUpperInvariant() ?? "";
        var existing = await db.FlightTypeMappingSet.FirstOrDefaultAsync(m => m.Code == code, ct);
        if (existing is null)
            return false;

        db.FlightTypeMappingSet.Remove(existing);
        await db.SaveChangesAsync(ct);
        registry.Invalidate(tenant.TenantId);
        return true;
    }

    private static string? Clean(string? value, int maxLength, string field)
    {
        value = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        return value?.Length > maxLength ? throw new FidsValidationException($"{field} is at most {maxLength} characters.") : value;
    }
}
