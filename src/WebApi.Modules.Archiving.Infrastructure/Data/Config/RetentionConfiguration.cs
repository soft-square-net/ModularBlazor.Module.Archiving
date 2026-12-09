using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using soft.square.net.WebApi.Modules.Archiving.Core.RetentionAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data.Config;

public sealed class AssetWithdrawalConfiguration : IEntityTypeConfiguration<AssetWithdrawal>
{
    public void Configure(EntityTypeBuilder<AssetWithdrawal> w)
    {
        w.ToTable("asset_withdrawals");
        w.Property(x => x.Id).ValueGeneratedNever();
        w.Property(x => x.Origin).HasMaxLength(20);
        w.Property(x => x.Reason).HasMaxLength(AssetWithdrawal.ReasonLength);
        w.Property(x => x.By).HasMaxLength(AssetWithdrawal.PersonLength);
        w.Property(x => x.EndedBy).HasMaxLength(AssetWithdrawal.PersonLength);
        w.HasIndex(x => new { x.TenantId, x.AssetId });
    }
}

public sealed class LegalHoldConfiguration : IEntityTypeConfiguration<LegalHold>
{
    public void Configure(EntityTypeBuilder<LegalHold> h)
    {
        h.ToTable("legal_holds");
        h.Property(x => x.Id).ValueGeneratedNever();
        h.Property(x => x.Case).HasMaxLength(LegalHold.CaseLength);
        h.Property(x => x.Reason).HasMaxLength(LegalHold.ReasonLength);
        h.Property(x => x.PlacedBy).HasMaxLength(LegalHold.PersonLength);
        h.Property(x => x.ReleasedBy).HasMaxLength(LegalHold.PersonLength);
        h.HasIndex(x => new { x.TenantId, x.AssetId });
    }
}

public sealed class RetentionPolicyConfiguration : IEntityTypeConfiguration<RetentionPolicy>
{
    public void Configure(EntityTypeBuilder<RetentionPolicy> p)
    {
        p.ToTable("retention_policies");
        p.Property(x => x.Id).ValueGeneratedNever();
        p.Property(x => x.SetBy).HasMaxLength(RetentionPolicy.PersonLength);
        // One policy per collection.
        p.HasIndex(x => new { x.TenantId, x.CollectionId }).IsUnique();
    }
}

public sealed class PurgeRequestConfiguration : IEntityTypeConfiguration<PurgeRequest>
{
    public void Configure(EntityTypeBuilder<PurgeRequest> r)
    {
        r.ToTable("purge_requests");
        r.Property(x => x.Id).ValueGeneratedNever();
        r.Property(x => x.OwnerTenantId).HasMaxLength(PurgeRequest.PersonLength);
        r.Property(x => x.FileName).HasMaxLength(300);
        r.Property(x => x.Source).HasMaxLength(20);
        r.Property(x => x.Reason).HasMaxLength(PurgeRequest.ReasonLength);
        r.Property(x => x.State).HasConversion<string>().HasMaxLength(DataSchemaConstants.EnumLength);
        r.Property(x => x.RequestedBy).HasMaxLength(PurgeRequest.PersonLength);
        r.Property(x => x.OwnerApprovedBy).HasMaxLength(PurgeRequest.PersonLength);
        r.Property(x => x.CentralApprovedBy).HasMaxLength(PurgeRequest.PersonLength);
        r.Property(x => x.RejectedBy).HasMaxLength(PurgeRequest.PersonLength);
        r.Property(x => x.RejectedReason).HasMaxLength(PurgeRequest.ReasonLength);
        r.Property(x => x.Failure).HasMaxLength(PurgeRequest.ReasonLength);
        r.HasIndex(x => new { x.TenantId, x.State });
        r.HasIndex(x => new { x.TenantId, x.AssetId });
        r.HasIndex(x => new { x.TenantId, x.OwnerTenantId });
    }
}

public sealed class OwnerNoticeConfiguration : IEntityTypeConfiguration<OwnerNotice>
{
    public void Configure(EntityTypeBuilder<OwnerNotice> n)
    {
        n.ToTable("owner_notices");
        n.Property(x => x.Id).ValueGeneratedNever();
        n.Property(x => x.Kind).HasMaxLength(20);
        n.Property(x => x.SourceFileId).HasMaxLength(OwnerNotice.KeyLength);
        n.Property(x => x.Reason).HasMaxLength(OwnerNotice.ReasonLength);
        n.Property(x => x.State).HasConversion<string>().HasMaxLength(DataSchemaConstants.EnumLength);
        n.Property(x => x.LastError).HasMaxLength(OwnerNotice.ReasonLength);
        n.HasIndex(x => new { x.TenantId, x.State });
    }
}
