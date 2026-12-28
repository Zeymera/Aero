using Aero.Fids.Domain.Flights;
using Aero.Fids.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Aero.Fids.Migrations.Seeders;

/// <summary>
/// Gives every tenant the default flight types FIDS requests: the passenger types C (Charter Passenger) and J (Scheduled Passenger).
/// A type that already has a row is left as the tenant set it, so running it again changes nothing.
/// </summary>
internal sealed partial class FlightTypeMappingSeeder(FidsDbContext db, ILogger<FlightTypeMappingSeeder> logger)
{
    public async Task SeedAsync(CancellationToken ct)
    {
        var existing = (await db.FlightTypeMappingSet.Select(m => m.Code).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = 0;
        foreach (var (code, name, category) in FlightTypeDefaults.Passenger)
        {
            if (existing.Contains(code))
                continue;

            db.FlightTypeMappingSet.Add(FlightTypeMapping.Create(code, name, category, requested: true));
            added++;
        }

        if (added == 0)
            return;

        await db.SaveChangesAsync(ct);
        LogSeeded(logger, added);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Seeded {Count} default FIDS flight type mappings.")]
    private static partial void LogSeeded(ILogger logger, int count);
}
