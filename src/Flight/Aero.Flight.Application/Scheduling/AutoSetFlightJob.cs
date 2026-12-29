using Aero.Flight.Application.AutoSet;
using Aero.Shared.Application.Tenancy;
using Aero.Shared.Contracts.Tenancy;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Quartz;

namespace Aero.Flight.Application.Scheduling;

[DisallowConcurrentExecution]
internal sealed class AutoSetFlightJob(
    IServiceScopeFactory scopeFactory, ITenantStore tenantStore, ILogger<AutoSetFlightJob> logger)
    : IJob
{
    public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        var tenantId = context.MergedJobDataMap.GetString("tenantId")!;
        return TenantQuartzRunner.RunForTenantAsync(
            scopeFactory, tenantStore, logger, "Auto set flight job", tenantId, ProcessForTenantAsync, cancellationToken);
    }

    private static Task ProcessForTenantAsync(IServiceProvider sp, TenantInfo tenant, CancellationToken ct) =>
        sp.GetRequiredService<AutoSetFlightProcessor>().ProcessAsync(ct);
}
