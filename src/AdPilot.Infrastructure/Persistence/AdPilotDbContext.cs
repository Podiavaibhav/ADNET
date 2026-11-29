using AdPilot.Application.Abstractions;
using AdPilot.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace AdPilot.Infrastructure.Persistence;

public sealed class AdPilotDbContext(
    DbContextOptions<AdPilotDbContext> options,
    ITenantScope tenantScope,
    TenantSessionContextInterceptor? sessionContext = null)
    : DbContext(options), IAdPilotDbContext
{
    private readonly ITenantScope _tenantScope = tenantScope;

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<User> Users => Set<User>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();
    public DbSet<Advertiser> Advertisers => Set<Advertiser>();
    public DbSet<Campaign> Campaigns => Set<Campaign>();
    public DbSet<SpendEntry> SpendEntries => Set<SpendEntry>();
    public DbSet<AdEvent> AdEvents => Set<AdEvent>();
    public DbSet<DailyCampaignStat> DailyCampaignStats => Set<DailyCampaignStat>();
    public DbSet<AttributionCredit> AttributionCredits => Set<AttributionCredit>();
    public DbSet<AttributionRun> AttributionRuns => Set<AttributionRun>();
    public DbSet<FailedEvent> FailedEvents => Set<FailedEvent>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        if (sessionContext is not null)
        {
            optionsBuilder.AddInterceptors(sessionContext);
        }
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        builder.Properties<DateOnly>()
            .HaveConversion<DateOnlyConverter>();
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        var money = new Action<Microsoft.EntityFrameworkCore.Metadata.Builders.PropertyBuilder<decimal>>(
            p => p.HasColumnType("decimal(18,2)"));

        b.Entity<Tenant>(e =>
        {
            e.ToTable("Tenants");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
        });

        b.Entity<User>(e =>
        {
            e.ToTable("Users");
            e.HasKey(x => x.Id);
            e.Property(x => x.Email).HasMaxLength(320).IsRequired();
            e.Property(x => x.NormalizedEmail).HasMaxLength(320).IsRequired();
            e.Property(x => x.PasswordHash).HasMaxLength(512).IsRequired();
            e.Property(x => x.Role).HasMaxLength(32).IsRequired();
            e.Property(x => x.CreatedAt).IsRequired();
            e.HasIndex(x => x.NormalizedEmail).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.Role });
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Advertiser>().WithMany()
                .HasForeignKey(x => new { x.TenantId, x.AdvertiserId })
                .HasPrincipalKey(a => new { a.TenantId, a.Id })
                .OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<RefreshToken>(e =>
        {
            e.ToTable("RefreshTokens");
            e.HasKey(x => x.Id);
            e.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
            e.Property(x => x.ReplacedByHash).HasMaxLength(64);
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => x.UserId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ApiKey>(e =>
        {
            e.ToTable("ApiKeys");
            e.HasKey(x => x.Id);
            e.Property(x => x.Prefix).HasMaxLength(24).IsRequired();
            e.Property(x => x.KeyHash).HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.Prefix).IsUnique();
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Advertiser>(e =>
        {
            e.ToTable("Advertisers");
            e.HasKey(x => x.Id);
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.CreatedAt).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
            e.HasQueryFilter(x => _tenantScope.TenantId == null || x.TenantId == _tenantScope.TenantId);
        });

        b.Entity<Campaign>(e =>
        {
            e.ToTable("Campaigns");
            e.HasKey(x => x.Id);
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.Channel).HasConversion<string>().HasMaxLength(16).IsRequired();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
            e.Property(x => x.Budget).HasColumnType("decimal(18,2)");
            e.Property(x => x.Spent).HasColumnType("decimal(18,2)");
            e.Property(x => x.RowVersion).IsRowVersion();
            e.Property(x => x.CreatedAt).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.AdvertiserId, x.Status });
            e.HasIndex(x => new { x.TenantId, x.Name });
            e.HasOne<Advertiser>().WithMany()
                .HasForeignKey(x => new { x.TenantId, x.AdvertiserId })
                .HasPrincipalKey(a => new { a.TenantId, a.Id })
                .OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint(
                "CK_Campaigns_Budget", "[Budget] > 0 AND [Spent] >= 0 AND [Spent] <= [Budget]"));
            e.HasQueryFilter(x => _tenantScope.TenantId == null || x.TenantId == _tenantScope.TenantId);
        });

        b.Entity<SpendEntry>(e =>
        {
            e.ToTable("SpendEntries");
            e.HasKey(x => x.Id);
            e.Property(x => x.Amount).HasColumnType("decimal(18,2)");
            e.Property(x => x.IdempotencyKey).HasMaxLength(128).IsRequired();
            e.Property(x => x.RequestHash).HasMaxLength(64).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.IdempotencyKey }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.CampaignId, x.OccurredAt });
            e.ToTable(t => t.HasCheckConstraint("CK_SpendEntries_Amount", "[Amount] > 0"));
            e.HasOne<Campaign>().WithMany()
                .HasForeignKey(x => new { x.TenantId, x.CampaignId })
                .HasPrincipalKey(c => new { c.TenantId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => _tenantScope.TenantId == null || x.TenantId == _tenantScope.TenantId);
        });

        b.Entity<AdEvent>(e =>
        {
            e.ToTable("AdEvents");
            e.HasKey(x => x.Id);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(16).IsRequired();
            e.Property(x => x.UserRef).HasMaxLength(64).IsRequired();
            e.Property(x => x.PayloadHash).HasMaxLength(64).IsRequired();
            e.Property(x => x.Revenue).HasColumnType("decimal(18,2)");
            e.HasIndex(x => new { x.TenantId, x.EventId }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.AdvertiserId, x.UserRef, x.OccurredAt })
                .HasDatabaseName("IX_AdEvents_Tenant_Advertiser_User_Time")
                .IncludeProperties(x => new { x.Type, x.CampaignId });
            e.HasIndex(x => new { x.TenantId, x.OccurredAt });
            e.ToTable(t => t.HasCheckConstraint("CK_AdEvents_Revenue", "[Revenue] >= 0"));
            e.HasOne<Advertiser>().WithMany()
                .HasForeignKey(x => new { x.TenantId, x.AdvertiserId })
                .HasPrincipalKey(a => new { a.TenantId, a.Id })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Campaign>().WithMany()
                .HasForeignKey(x => new { x.TenantId, x.CampaignId })
                .HasPrincipalKey(c => new { c.TenantId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => _tenantScope.TenantId == null || x.TenantId == _tenantScope.TenantId);
        });

        b.Entity<DailyCampaignStat>(e =>
        {
            e.ToTable("DailyCampaignStats");
            e.HasKey(x => new { x.TenantId, x.CampaignId, x.Date });
            e.HasOne<Campaign>().WithMany()
                .HasForeignKey(x => new { x.TenantId, x.CampaignId })
                .HasPrincipalKey(c => new { c.TenantId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => _tenantScope.TenantId == null || x.TenantId == _tenantScope.TenantId);
        });

        b.Entity<AttributionCredit>(e =>
        {
            e.ToTable("AttributionCredits");
            e.HasKey(x => x.Id);
            e.Property(x => x.Model).HasConversion<string>().HasMaxLength(16).IsRequired();
            e.Property(x => x.Fraction).HasColumnType("decimal(9,6)");
            e.Property(x => x.Revenue).HasColumnType("decimal(18,2)");
            e.HasIndex(x => new { x.TenantId, x.ConversionId, x.Model, x.TouchId }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.Model, x.CampaignId });
            e.HasOne<Campaign>().WithMany()
                .HasForeignKey(x => new { x.TenantId, x.CampaignId })
                .HasPrincipalKey(c => new { c.TenantId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AttributionRun>().WithMany()
                .HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Cascade);
            e.HasQueryFilter(x => _tenantScope.TenantId == null || x.TenantId == _tenantScope.TenantId);
        });

        b.Entity<AttributionRun>(e =>
        {
            e.ToTable("AttributionRuns");
            e.HasKey(x => x.Id);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
            e.Property(x => x.Error).HasMaxLength(400);
            e.HasIndex(x => new { x.TenantId, x.AdvertiserId, x.Status });
            e.HasOne<Advertiser>().WithMany()
                .HasForeignKey(x => new { x.TenantId, x.AdvertiserId })
                .HasPrincipalKey(a => new { a.TenantId, a.Id })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => _tenantScope.TenantId == null || x.TenantId == _tenantScope.TenantId);
        });

        b.Entity<FailedEvent>(e =>
        {
            e.ToTable("FailedEvents");
            e.HasKey(x => x.Id);
            e.Property(x => x.Reason).HasMaxLength(400).IsRequired();
            e.Property(x => x.CorrelationId).HasMaxLength(64).IsRequired();
            e.Property(x => x.Payload).IsRequired();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.EventId }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.Status, x.CreatedAt });
            e.HasQueryFilter(x => _tenantScope.TenantId == null || x.TenantId == _tenantScope.TenantId);
        });

        b.Entity<AuditLog>(e =>
        {
            e.ToTable("AuditLogs");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedOnAdd();
            e.Property(x => x.Action).HasMaxLength(64).IsRequired();
            e.Property(x => x.Entity).HasMaxLength(64).IsRequired();
            e.Property(x => x.EntityId).HasMaxLength(64).IsRequired();
            e.Property(x => x.Changes).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.At }).IsDescending(false, true);
            e.HasIndex(x => new { x.TenantId, x.Entity, x.EntityId });
            e.HasQueryFilter(x => _tenantScope.TenantId == null || x.TenantId == _tenantScope.TenantId);
        });
    }

    private sealed class DateOnlyConverter : ValueConverter<DateOnly, DateTime>
    {
        public DateOnlyConverter() : base(
            d => d.ToDateTime(TimeOnly.MinValue),
            d => DateOnly.FromDateTime(d))
        {
        }
    }
}
