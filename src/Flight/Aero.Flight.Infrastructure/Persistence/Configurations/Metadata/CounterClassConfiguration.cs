using Aero.Flight.Domain.Audit.MetaData;
using Aero.Flight.Domain.Metadatas;
using Aero.Shared.Infrastructure.Extensions;
using Aero.Shared.Infrastructure.Persistence.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aero.Flight.Infrastructure.Persistence.Configurations.Metadata;

internal sealed class CounterClassConfiguration : IEntityTypeConfiguration<CounterClass>
{
    public void Configure(EntityTypeBuilder<CounterClass> builder)
    {
        builder.ToTable("CounterClass", "metadata");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).IsRequired().HasMaxLength(10).HasColumnType("citext").HasColumnName("Code");
        builder.Property(c => c.Description).IsRequired().HasMaxLength(50);
        builder.Property(c => c.SortOrder).HasDefaultValue(0);
        builder.Property(c => c.IsActive).HasDefaultValue(true);
        builder.Property(c => c.IsDefault).HasDefaultValue(false);
        builder.HasIndex(c => c.IsDefault).IsUnique().HasFilter("\"IsDefault\"");

        AuditConfiguration.Apply<CounterClass, string>(builder);
        builder.HasAuditType<CounterClass, CounterClassAudit>();
    }
}
