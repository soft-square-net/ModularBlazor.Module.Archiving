using System.Reflection;
using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.ConnectorAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.RecordAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.RequestAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data;

/// <summary>
/// The module's tenant data: schema "archiving" in each tenant's database (table prefix on engines without schemas).
/// The platform's <see cref="TenantDbContext"/> adds the tenant filter on every <c>ITenantOwned</c> entity, stamps the
/// tenant on save and dispatches domain events. The entity mappings are the <c>IEntityTypeConfiguration</c> classes in
/// <c>Data/Config</c>; the migrations, one set per engine, are in <c>Data/Migrations/&lt;Provider&gt;</c>.
/// <para><see cref="UsesIntegrationEvents"/> maps the platform's integration outbox and inbox (tables
/// <c>integration_outbox</c> and <c>integration_inbox</c> in this schema; migration <c>IntegrationEvents</c>). A module
/// that neither publishes nor subscribes removes the override, that migration and <c>AddIntegrationEvents</c>.</para>
/// </summary>
public sealed class ArchivingDbContext(DbContextOptions<ArchivingDbContext> options, ITenantContext tenant) : TenantDbContext(options, tenant)
{
    protected override string Schema => "archiving";

    protected override bool UsesIntegrationEvents => true;

    public DbSet<ArchiveRecord> Records => Set<ArchiveRecord>();
    public DbSet<ArchiveSnapshot> Snapshots => Set<ArchiveSnapshot>();

    // The central archive (Central mode; the tables exist in every tenant's database, empty where the module runs as a connector).
    public DbSet<Collection> Collections => Set<Collection>();
    public DbSet<ArchiveAsset> Assets => Set<ArchiveAsset>();
    public DbSet<ActivityEntry> Activity => Set<ActivityEntry>();
    public DbSet<TermMapping> TermMappings => Set<TermMapping>();

    // The publication's connector to the central archive (Connector mode; empty in the archive's own tenant).
    public DbSet<DepositRule> DepositRules => Set<DepositRule>();
    public DbSet<SentDeposit> SentDeposits => Set<SentDeposit>();
    public DbSet<CentralCopy> Copies => Set<CentralCopy>();
    public DbSet<ConnectorLog> ConnectorLogs => Set<ConnectorLog>();
    public DbSet<BackfillJob> BackfillJobs => Set<BackfillJob>();

    // Access requests (D5a): in the archive tenant, the requests with the workflow's notices and applied commands; in a publication, the notices of what it was told.
    public DbSet<AccessRequest> AccessRequests => Set<AccessRequest>();
    public DbSet<RequestOccurrence> RequestOccurrences => Set<RequestOccurrence>();
    public DbSet<RequestCommand> RequestCommands => Set<RequestCommand>();
    public DbSet<RequestNotice> RequestNotices => Set<RequestNotice>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());

        if (Database.ProviderName == "Oracle.EntityFrameworkCore")
        {
            // Oracle maps an unbounded string to NVARCHAR2(2000); a snapshot's event and published document are longer.
            modelBuilder.Entity<ArchiveSnapshot>().Property(s => s.Event).HasColumnType("NCLOB");
            modelBuilder.Entity<ArchiveSnapshot>().Property(s => s.Body).HasColumnType("NCLOB");

            // Oracle stores '' as NULL, and these may be empty (a post without categories or a summary, an event without a
            // user): the columns take NULL there, and the entities read NULL back as "" through nullable backing fields.
            foreach (var name in new[] { nameof(ArchiveRecord.Title), nameof(ArchiveRecord.PostKind), nameof(ArchiveRecord.PressId),
                         nameof(ArchiveRecord.PrimaryCategoryId), nameof(ArchiveRecord.Categories), nameof(ArchiveRecord.Languages),
                         nameof(ArchiveRecord.Texts), nameof(ArchiveRecord.Addresses), nameof(ArchiveRecord.SearchKey) })
                modelBuilder.Entity<ArchiveRecord>().Property(name).IsRequired(false);
            modelBuilder.Entity<ArchiveSnapshot>().Property(s => s.Title).IsRequired(false);
            modelBuilder.Entity<ArchiveSnapshot>().Property(s => s.By).IsRequired(false);

            // The central archive's long texts are unbounded there too (a title list and a search key past 2000 characters).
            modelBuilder.Entity<ArchiveAsset>().Property(a => a.Texts).HasColumnType("NCLOB");
            modelBuilder.Entity<ArchiveAsset>().Property(a => a.SearchKey).HasColumnType("NCLOB");
        }
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        // SQLite (the integration tests) cannot sort or compare DateTimeOffset in SQL; the archive search does. Stored as
        // a number there, EF's documented workaround. The four real engines are unaffected.
        if (Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
        {
            configurationBuilder.Properties<DateTimeOffset>().HaveConversion<Microsoft.EntityFrameworkCore.Storage.ValueConversion.DateTimeOffsetToBinaryConverter>();
            configurationBuilder.Properties<DateTimeOffset?>().HaveConversion<Microsoft.EntityFrameworkCore.Storage.ValueConversion.DateTimeOffsetToBinaryConverter>();
        }
    }
}
