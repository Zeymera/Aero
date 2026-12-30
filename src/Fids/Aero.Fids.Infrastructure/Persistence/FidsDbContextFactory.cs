using Aero.Fids.Application.Persistence;
using Aero.Shared.Infrastructure.Interceptors;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Aero.Fids.Infrastructure.Persistence;

public sealed class FidsDbContextFactory : IFidsDbContextFactory
{
    // Every context gets its own audit interceptor: it keeps the pending changes of one context. The user comes from
    // AuditUser (the request or circuit user); background services have none, so their rows say "system".
    public static FidsDbContext Create(string connectionString, TimeProvider? timeProvider = null)
    {
        var builder = new DbContextOptionsBuilder<FidsDbContext>()
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsAssembly("AeroFlight.Migrations"))
            // HttpContextAccessor keeps the request in a static AsyncLocal, so a new one reads the current request.
            .AddInterceptors(new AuditInterceptor(new HttpContextAccessor(), timeProvider ?? TimeProvider.System));
#if DEBUG
        builder.EnableSensitiveDataLogging().EnableDetailedErrors();
#endif
        return new FidsDbContext(builder.Options);
    }

    IFidsDbContext IFidsDbContextFactory.Create(string connectionString) => Create(connectionString);
}
