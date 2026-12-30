using Aero.Fids.Application.Persistence;
using Aero.Fids.Domain.AirlineLogos;
using Aero.Fids.Domain.Boards;
using Aero.Fids.Domain.Flights;
using Aero.Fids.Domain.ScreenDesigns;
using Aero.Fids.Domain.Settings;
using Aero.Fids.Domain.Signages;
using Aero.Fids.Domain.Audit;
using Aero.Shared.Domain;
using Aero.Shared.Domain.Identity;
using Aero.Shared.Domain.Identity.Audits;
using Aero.Shared.Infrastructure.Extensions;
using Aero.Shared.Infrastructure.Persistence.Configuration;
using Aero.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aero.Fids.Infrastructure.Persistence;

public sealed class FidsDbContext(DbContextOptions<FidsDbContext> options) : DataStoreContext(options), IFidsDbContext
{
    public DbSet<User> FidsUserSet => Set<User>();
    public DbSet<DisplayClient> DisplayClientSet => Set<DisplayClient>();
    public DbSet<DisplayClientGroup> DisplayClientGroupSet => Set<DisplayClientGroup>();
    public DbSet<FidsSetting> FidsSettingSet => Set<FidsSetting>();
    public DbSet<ScreenLanguage> ScreenLanguageSet => Set<ScreenLanguage>();
    public DbSet<ScreenTranslation> ScreenTranslationSet => Set<ScreenTranslation>();
    public DbSet<FieldMapping> FieldMappingSet => Set<FieldMapping>();
    public DbSet<StatusMapping> StatusMappingSet => Set<StatusMapping>();
    public DbSet<FlightTypeMapping> FlightTypeMappingSet => Set<FlightTypeMapping>();
    public DbSet<SignageImage> SignageImageSet => Set<SignageImage>();
    public DbSet<AirlineLogo> AirlineLogoSet => Set<AirlineLogo>();
    public DbSet<ScreenDesign> ScreenDesignSet => Set<ScreenDesign>();
    public DbSet<ScreenDesignVersion> ScreenDesignVersionSet => Set<ScreenDesignVersion>();
    public DbSet<ScreenDesignFile> ScreenDesignFileSet => Set<ScreenDesignFile>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(entity =>
        {
            entity.ToTable("User", "identity");
            entity.HasAuditType<User, UserAudit>();
            entity.IgnoreAudit(u => u.PasswordHash);
            entity.HasKey(u => u.Id);
            entity.Property(u => u.Username).IsRequired().HasMaxLength(100);
            entity.HasIndex(u => u.Username).IsUnique();
            entity.Property(u => u.PasswordHash).IsRequired().HasMaxLength(200);
        });

        modelBuilder.Entity<Role>(entity =>
        {
            entity.ToTable("Role", "identity");
            entity.HasAuditType<Role, RoleAudit>();
            entity.HasKey(r => r.Id);
            entity.Property(r => r.Id).HasColumnName("Name").HasMaxLength(50);
        });

        // Many-to-many between users and roles.
        modelBuilder.Entity<UserRole>(entity =>
        {
            entity.ToTable("UserRole", "identity");
            entity.HasAuditType<UserRole, UserRoleAudit>();
            entity.HasKey(ur => new { ur.UserId, ur.RoleName });
            entity.Property(ur => ur.RoleName).HasMaxLength(50);
            entity.HasOne(ur => ur.User).WithMany(u => u.Roles).HasForeignKey(ur => ur.UserId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(ur => ur.Role).WithMany(r => r.UserRoles).HasForeignKey(ur => ur.RoleName).OnDelete(DeleteBehavior.Restrict);
        });

        // The shared entity maps to public."RefreshTokenSet" by convention; here it is in identity, as in Scanner.
        modelBuilder.Entity<RefreshToken>().ToTable("RefreshToken", "identity");

        // DataStoreContext exposes these sets too, so EF needs their keys.
        modelBuilder.Entity<Permission>(entity =>
        {
            entity.ToTable("Permission", "identity");
            entity.HasKey(p => p.Code);
            entity.HasAuditType<Permission, PermissionAudit>();
        });
        modelBuilder.Entity<RolePermission>(entity =>
        {
            entity.ToTable("RolePermission", "identity");
            entity.HasKey(rp => new { rp.RoleName, rp.PermissionCode });
        });
        // Not used by FIDS itself; the shared set creates the table, so it is in the same schema as in Flight.
        modelBuilder.Entity<AeroConfiguration>(entity =>
        {
            entity.ToTable("AeroConfiguration", "ops");
            entity.HasAuditType<AeroConfiguration, AeroConfigurationAudit>();
        });

        modelBuilder.Entity<DisplayClient>(entity =>
        {
            entity.ToTable("DisplayClient", "metadata");
            entity.HasAuditType<DisplayClient, DisplayClientAudit>();
            entity.HasKey(d => d.Id);
            entity.Property(d => d.Name).IsRequired().HasMaxLength(100);
            entity.HasIndex(d => d.Name).IsUnique();
            entity.Property(d => d.Type).IsRequired().HasMaxLength(20);
            entity.Property(d => d.ResourceCode).HasMaxLength(20);
            entity.Property(d => d.Location).HasMaxLength(200);
            entity.Property(d => d.Language).HasMaxLength(ScreenLanguage.MaxCodeLength);
            entity.Property(d => d.ScreenCount).HasDefaultValue(1);
            entity.Ignore(d => d.IsBank);
            entity.Property(d => d.IsActive).HasDefaultValue(true);
            // A design in use cannot be deleted: ScreenDesignService checks first, and the key enforces it.
            entity.HasOne<ScreenDesign>().WithMany().HasForeignKey(d => d.ScreenDesignId).OnDelete(DeleteBehavior.Restrict);
            // A client is in exactly one group. DisplayClientGroupService moves the clients out before it deletes a group, and the key enforces it.
            entity.HasOne<DisplayClientGroup>().WithMany().HasForeignKey(d => d.GroupId).IsRequired().OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DisplayClientGroup>(entity =>
        {
            entity.ToTable("DisplayClientGroup", "metadata");
            entity.HasAuditType<DisplayClientGroup, DisplayClientGroupAudit>();
            entity.HasKey(g => g.Id);
            entity.Property(g => g.Name).IsRequired().HasMaxLength(DisplayClientGroup.MaxNameLength);
            entity.Ignore(g => g.IsRoot);
            // Names are unique among siblings, ignoring letter case: DisplayClientGroupService checks that. This key stops exact duplicates;
            // the root (no parent) is created once with the database.
            entity.HasIndex(g => new { g.ParentId, g.Name }).IsUnique();
            // Deleting a group moves its subgroups and clients to its parent first, so the key never has to cascade.
            entity.HasOne<DisplayClientGroup>().WithMany().HasForeignKey(g => g.ParentId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ScreenDesign>(entity =>
        {
            entity.ToTable("ScreenDesign", "metadata");
            entity.HasAuditType<ScreenDesign, ScreenDesignAudit>();
            entity.HasKey(d => d.Id);
            entity.Property(d => d.Name).IsRequired().HasMaxLength(100);
            entity.HasIndex(d => d.Name).IsUnique();
            entity.Property(d => d.ScreenType).IsRequired().HasMaxLength(20);
            entity.Property(d => d.Description).HasMaxLength(500);
            // One default design per screen type.
            entity.HasIndex(d => d.ScreenType).IsUnique().HasFilter("\"IsDefault\"");
            entity.HasMany(d => d.Versions).WithOne().HasForeignKey(v => v.ScreenDesignId).OnDelete(DeleteBehavior.Cascade);
            // No key to the published version: design and version would depend on each other. ScreenDesign.Publish
            // only accepts one of the design's own versions.
        });

        modelBuilder.Entity<ScreenDesignVersion>(entity =>
        {
            entity.ToTable("ScreenDesignVersion", "metadata");
            entity.HasAuditType<ScreenDesignVersion, ScreenDesignVersionAudit>();
            entity.HasKey(v => v.Id);
            entity.HasIndex(v => new { v.ScreenDesignId, v.Number }).IsUnique();
            entity.Property(v => v.EntryFile).IsRequired().HasMaxLength(260);
            entity.Property(v => v.Note).HasMaxLength(500);
            entity.HasMany(v => v.Files).WithOne().HasForeignKey(f => f.ScreenDesignVersionId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ScreenDesignFile>(entity =>
        {
            entity.ToTable("ScreenDesignFile", "metadata");
            entity.HasAuditType<ScreenDesignFile, ScreenDesignFileAudit>();
            entity.IgnoreAudit(f => f.Content);
            entity.HasKey(f => f.Id);
            entity.HasIndex(f => new { f.ScreenDesignVersionId, f.Path }).IsUnique();
            entity.Property(f => f.Path).IsRequired().HasMaxLength(260);
            entity.Property(f => f.ContentType).IsRequired().HasMaxLength(100);
            entity.Property(f => f.Content).IsRequired();
            entity.Property(f => f.Hash).IsRequired().HasMaxLength(64);
        });

        modelBuilder.Entity<FieldMapping>(entity =>
        {
            entity.ToTable("FieldMapping", "metadata");
            entity.HasAuditType<FieldMapping, FieldMappingAudit>();
            entity.HasKey(f => f.Id);
            entity.Property(f => f.TargetField).IsRequired().HasMaxLength(30);
            entity.Property(f => f.FlightType).HasMaxLength(20);
            entity.Property(f => f.SourcePath).IsRequired().HasMaxLength(200);
            entity.Property(f => f.RuleOperator).HasMaxLength(20);
            entity.Property(f => f.RuleValue).HasMaxLength(200);
            // Not DB-unique — Postgres treats NULL FlightType as distinct, so "one default row per
            // target" is enforced in FieldMappingService instead. This index is just for lookups.
            entity.HasIndex(f => new { f.TargetField, f.FlightType });
        });

        modelBuilder.Entity<StatusMapping>(entity =>
        {
            entity.ToTable("StatusMapping", "metadata");
            entity.HasAuditType<StatusMapping, StatusMappingAudit>();
            entity.HasKey(s => s.Id);
            entity.Property(s => s.Dimension).IsRequired().HasMaxLength(20);
            entity.Property(s => s.FlightType).HasMaxLength(20);
            entity.Property(s => s.ExternalValue).IsRequired().HasMaxLength(50);
            entity.Property(s => s.InternalValue).IsRequired().HasMaxLength(20);
            // Not DB-unique — Postgres treats NULL FlightType as distinct, so "one row per
            // (Dimension, FlightType, ExternalValue)" is enforced in StatusMappingService instead.
            entity.HasIndex(s => new { s.Dimension, s.FlightType, s.ExternalValue });
        });

        modelBuilder.Entity<FlightTypeMapping>(entity =>
        {
            entity.ToTable("FlightTypeMapping", "metadata");
            entity.HasAuditType<FlightTypeMapping, FlightTypeMappingAudit>();
            entity.HasKey(f => f.Id);
            entity.Property(f => f.Code).IsRequired().HasMaxLength(10);
            entity.Property(f => f.Name).HasMaxLength(100);
            entity.Property(f => f.Category).HasMaxLength(10);
            entity.HasIndex(f => f.Code).IsUnique();
        });

        modelBuilder.Entity<SignageImage>(entity =>
        {
            entity.ToTable("SignageImage", "metadata");
            entity.HasAuditType<SignageImage, SignageImageAudit>();
            entity.IgnoreAudit(s => s.ImageData);
            entity.HasKey(s => s.Id);
            entity.Property(s => s.Name).IsRequired().HasMaxLength(200);
            entity.Property(s => s.ContentType).IsRequired().HasMaxLength(100);
            entity.Property(s => s.ImageData).IsRequired();
        });

        modelBuilder.Entity<AirlineLogo>(entity =>
        {
            entity.ToTable("AirlineLogo", "metadata");
            entity.HasAuditType<AirlineLogo, AirlineLogoAudit>();
            entity.IgnoreAudit(l => l.ImageData);
            entity.HasKey(l => l.Id);
            entity.Property(l => l.AirlineCode).IsRequired().HasMaxLength(AirlineLogo.MaxCodeLength);
            entity.Property(l => l.SizeName).IsRequired().HasMaxLength(AirlineLogo.MaxSizeNameLength);
            // Empty for the normal logo. Existing rows are the normal logo.
            entity.Property(l => l.Purpose).IsRequired().HasMaxLength(AirlineLogo.MaxPurposeLength).HasDefaultValue(string.Empty);
            // Image (0) or Text (1). A text entry has empty image columns and its text in DefaultText and AirlineLogoText.
            entity.Property(l => l.Kind).IsRequired().HasDefaultValue(AirlineLogoKind.Image);
            entity.Property(l => l.ContentType).IsRequired().HasMaxLength(50);
            entity.Property(l => l.ImageData).IsRequired();
            entity.Property(l => l.Checksum).IsRequired().HasMaxLength(64);
            entity.Property(l => l.DefaultText).HasMaxLength(AirlineLogo.MaxTextLength);
            entity.Property(l => l.UploadedBy).IsRequired().HasMaxLength(200);
            // The tenant is the database. The service stores the code and purpose upper case and the size name lower case, so this key is case-insensitive.
            entity.HasIndex(l => new { l.AirlineCode, l.SizeName, l.Purpose }).IsUnique();
            entity.HasMany(l => l.Texts).WithOne().HasForeignKey(t => t.AirlineLogoId).OnDelete(DeleteBehavior.Cascade);
            entity.Navigation(l => l.Texts).UsePropertyAccessMode(PropertyAccessMode.Field);
        });

        modelBuilder.Entity<AirlineLogoText>(entity =>
        {
            entity.ToTable("AirlineLogoText", "metadata");
            entity.HasAuditType<AirlineLogoText, AirlineLogoTextAudit>();
            entity.HasKey(t => new { t.AirlineLogoId, t.LanguageCode });
            entity.Property(t => t.LanguageCode).IsRequired().HasMaxLength(AirlineLogoText.MaxLanguageCodeLength);
            entity.Property(t => t.Text).IsRequired().HasMaxLength(AirlineLogo.MaxTextLength);
        });

        modelBuilder.Entity<FidsSetting>(entity =>
        {
            entity.ToTable("FidsSetting", "ops");
            entity.HasAuditType<FidsSetting, FidsSettingAudit>();
            // The marker of what the seeder already added can be large: its changes stay in the history, the value shows as ***.
            entity.RedactAudit(s => s.Value, s => s.Key == FidsSettingKeys.SeededTexts);
            entity.HasKey(s => s.Key);
            entity.Property(s => s.Key).HasMaxLength(100);
            entity.Property(s => s.Value).IsRequired();
        });

        modelBuilder.Entity<ScreenLanguage>(entity =>
        {
            entity.ToTable("ScreenLanguage", "metadata");
            entity.HasAuditType<ScreenLanguage, ScreenLanguageAudit>();
            entity.HasKey(l => l.Code);
            entity.Property(l => l.Code).HasMaxLength(ScreenLanguage.MaxCodeLength);
            entity.Property(l => l.Name).IsRequired().HasMaxLength(ScreenLanguage.MaxNameLength);
        });

        modelBuilder.Entity<ScreenTranslation>(entity =>
        {
            entity.ToTable("ScreenTranslation", "metadata");
            entity.HasAuditType<ScreenTranslation, ScreenTranslationAudit>();
            entity.HasKey(t => new { t.LanguageCode, t.Key });
            entity.Property(t => t.LanguageCode).HasMaxLength(ScreenLanguage.MaxCodeLength);
            entity.Property(t => t.Key).HasMaxLength(50);
            entity.Property(t => t.Text).IsRequired().HasMaxLength(ScreenTexts.MaxLength);
            entity.HasOne<ScreenLanguage>().WithMany().HasForeignKey(t => t.LanguageCode).OnDelete(DeleteBehavior.Cascade);
        });

        base.OnModelCreating(modelBuilder);
        // The user, role and permission audit tables are mapped in the shared project.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(BaseAuditConfiguration<>).Assembly);
    }
}
