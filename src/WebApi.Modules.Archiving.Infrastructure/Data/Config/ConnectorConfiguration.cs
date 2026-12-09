using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using soft.square.net.WebApi.Modules.Archiving.Core.ConnectorAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data.Config;

public sealed class DepositRuleConfiguration : IEntityTypeConfiguration<DepositRule>
{
    public void Configure(EntityTypeBuilder<DepositRule> rule)
    {
        rule.ToTable("deposit_rules");
        rule.Property(r => r.Id).ValueGeneratedNever();
        rule.Property(r => r.Kind).HasMaxLength(DepositRule.KindLength);
        rule.Property(r => r.FolderName).HasMaxLength(DepositRule.NameLength);
        rule.Property(r => r.PostKinds).HasMaxLength(DepositRule.ListLength);
        rule.Property(r => r.Licences).HasMaxLength(DepositRule.ListLength);
        rule.Property(r => r.UpdatedBy).HasMaxLength(DepositRule.PersonLength);
        rule.HasIndex(r => new { r.TenantId, r.Kind });
    }
}

public sealed class SentDepositConfiguration : IEntityTypeConfiguration<SentDeposit>
{
    public void Configure(EntityTypeBuilder<SentDeposit> deposit)
    {
        deposit.ToTable("sent_deposits");
        deposit.Property(d => d.Id).ValueGeneratedNever();
        deposit.Property(d => d.SourceFileId).HasMaxLength(SentDeposit.KeyLength);
        deposit.Property(d => d.FileName).HasMaxLength(SentDeposit.NameLength);
        deposit.Property(d => d.Rule).HasMaxLength(DepositRule.KindLength);
        deposit.Property(d => d.State).HasConversion<string>().HasMaxLength(DataSchemaConstants.EnumLength);
        deposit.Property(d => d.Sha256).HasMaxLength(SentDeposit.HashLength);
        deposit.Property(d => d.LastError).HasMaxLength(SentDeposit.ReasonLength);
        deposit.Property(d => d.RequestedBy).HasMaxLength(SentDeposit.PersonLength);
        // One row per file version: a second queue of it finds this one.
        deposit.HasIndex(d => new { d.TenantId, d.SourceFileId, d.SourceVersion }).IsUnique();
        deposit.HasIndex(d => new { d.TenantId, d.State });
    }
}

public sealed class BackfillJobConfiguration : IEntityTypeConfiguration<BackfillJob>
{
    public void Configure(EntityTypeBuilder<BackfillJob> job)
    {
        job.ToTable("backfill_jobs");
        job.Property(j => j.Id).ValueGeneratedNever();
        job.Property(j => j.State).HasConversion<string>().HasMaxLength(DataSchemaConstants.EnumLength);
        job.Property(j => j.LastError).HasMaxLength(BackfillJob.ReasonLength);
        job.Property(j => j.StartedBy).HasMaxLength(BackfillJob.PersonLength);
        job.HasIndex(j => new { j.TenantId, j.State });
    }
}

public sealed class CentralCopyConfiguration : IEntityTypeConfiguration<CentralCopy>
{
    public void Configure(EntityTypeBuilder<CentralCopy> copy)
    {
        copy.ToTable("central_copies");
        copy.Property(c => c.Id).ValueGeneratedNever();
        copy.Property(c => c.FileName).HasMaxLength(CentralCopy.NameLength);
        copy.Property(c => c.State).HasConversion<string>().HasMaxLength(DataSchemaConstants.EnumLength);
        copy.Property(c => c.Failure).HasMaxLength(CentralCopy.ReasonLength);
        copy.Property(c => c.FlagReason).HasMaxLength(CentralCopy.ReasonLength);
        copy.Property(c => c.CreatedBy).HasMaxLength(CentralCopy.PersonLength);
        copy.HasIndex(c => new { c.TenantId, c.AssetId });
        copy.HasIndex(c => new { c.TenantId, c.Flagged });
    }
}

public sealed class ConnectorLogConfiguration : IEntityTypeConfiguration<ConnectorLog>
{
    public void Configure(EntityTypeBuilder<ConnectorLog> log)
    {
        log.ToTable("connector_log");
        log.Property(l => l.Id).ValueGeneratedNever();
        log.Property(l => l.Kind).HasMaxLength(ConnectorLog.KindLength);
        log.Property(l => l.UserId).HasMaxLength(ConnectorLog.PersonLength);
        log.Property(l => l.ActingUserId).HasMaxLength(ConnectorLog.PersonLength);
        log.Property(l => l.Detail).HasMaxLength(ConnectorLog.DetailLength);
        log.HasIndex(l => new { l.TenantId, l.At });
    }
}
