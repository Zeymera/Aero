using Aero.Flight.Domain.Scheduling;
using Aero.Flight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Aero.Flight.Migrations.Seeders;

internal sealed partial class JobScheduleSeeder(AeroFlightDbContext db, ILogger<JobScheduleSeeder> logger)
{
    public async Task SeedAsync(CancellationToken ct)
    {
        await RenameLegacyAsync("MessaggeCleanupJob", "MessageCleanupJob", ct);
        // Creates random flights, so a new tenant starts with it off. An operator can switch it on for a demo tenant.
        await EnsureAsync("FlightCreatorJob", "0 0 2 * * ?", null, ct, enabled: false);
        await EnsureAsync("OutboxDispatchJob", null, 2, ct);
        await EnsureAsync("InboxProcessorJob", null, 2, ct);
        await EnsureAsync("MessageCleanupJob", null, 3600, ct);
        await EnsureAsync("SeasonalFlightScheduleProcessorJob", "0 30 1 * * ?", null, ct);
        // Does nothing unless the tenant switches SmallAirport.AutoTouchdown.Enabled or SmallAirport.AutoTakeOff.Enabled on.
        await EnsureAsync("SmallAirportFlightJob", null, 60, ct);
    }

    private async Task RenameLegacyAsync(string oldName, string newName, CancellationToken ct)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            UPDATE ops."JobSchedule" SET "Id" = {1} WHERE "Id" = {0}
              AND NOT EXISTS (SELECT 1 FROM ops."JobSchedule" WHERE "Id" = {1})
            """, [oldName, newName], ct);
    }

    private async Task EnsureAsync(string jobName, string? cronExpression, int? intervalSeconds, CancellationToken ct, bool enabled = true)
    {
        var exists = await db.JobScheduleSet.AnyAsync(s => s.Id == jobName, ct);
        if (exists) return;

        var schedule = JobSchedule.Create(jobName, cronExpression, intervalSeconds);
        if (!enabled)
            schedule.Disable();
        db.JobScheduleSet.Add(schedule);
        await db.SaveChangesAsync(ct);
        LogCreated(logger, jobName);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Job schedule '{JobName}' created.")]
    private static partial void LogCreated(ILogger logger, string jobName);
}
