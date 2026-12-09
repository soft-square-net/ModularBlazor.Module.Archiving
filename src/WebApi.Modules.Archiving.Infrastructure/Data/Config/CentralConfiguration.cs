using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data.Config;

public sealed class CollectionConfiguration : IEntityTypeConfiguration<Collection>
{
    public void Configure(EntityTypeBuilder<Collection> collection)
    {
        collection.ToTable("collections");
        collection.Property(c => c.Id).ValueGeneratedNever();
        collection.Property(c => c.SourceTenantId).HasMaxLength(Collection.TenantLength);
        collection.Property(c => c.Name).HasMaxLength(Collection.NameLength);
        collection.Property(c => c.DefaultVisibility).HasConversion<string>().HasMaxLength(DataSchemaConstants.EnumLength);
        collection.Property(c => c.State).HasConversion<string>().HasMaxLength(DataSchemaConstants.EnumLength);
        // Two deposits racing for the last bytes of a quota: the second save finds a newer revision and is retried.
        collection.Property(c => c.Revision).IsConcurrencyToken();
        // One collection per depositing publication.
        collection.HasIndex(c => new { c.TenantId, c.SourceTenantId }).IsUnique();
    }
}

public sealed class AssetConfiguration : IEntityTypeConfiguration<ArchiveAsset>
{
    public void Configure(EntityTypeBuilder<ArchiveAsset> asset)
    {
        asset.ToTable("assets");
        asset.Property(a => a.Id).ValueGeneratedNever();
        asset.Property(a => a.SourceTenantId).HasMaxLength(Collection.TenantLength);
        asset.Property(a => a.SourceFileId).HasMaxLength(ArchiveAsset.KeyLength);
        asset.Property(a => a.Sha256).HasMaxLength(ArchiveAsset.HashLength);
        asset.Property(a => a.FileName).HasMaxLength(ArchiveAsset.NameLength);
        asset.Property(a => a.ContentType).HasMaxLength(ArchiveAsset.KeyLength);
        asset.Property(a => a.Visibility).HasConversion<string>().HasMaxLength(DataSchemaConstants.EnumLength);
        asset.Property(a => a.State).HasConversion<string>().HasMaxLength(DataSchemaConstants.EnumLength);
        asset.Property(a => a.AllowedTenants).HasMaxLength(ArchiveAsset.ListLength);
        asset.Property(a => a.Licence).HasMaxLength(ArchiveAsset.KeyLength);
        asset.Property(a => a.Texts).HasMaxLength(ArchiveAsset.TextLength);
        asset.Property(a => a.Credit).HasMaxLength(ArchiveAsset.NameLength);
        asset.Property(a => a.Keywords).HasMaxLength(ArchiveAsset.ListLength);
        asset.Property(a => a.Terms).HasMaxLength(ArchiveAsset.ListLength);
        asset.Property(a => a.Links).HasMaxLength(ArchiveAsset.ListLength);
        asset.Property(a => a.Language).HasMaxLength(20);
        asset.Property(a => a.SourceUnitPath).HasMaxLength(ArchiveAsset.PathLength);
        asset.Property(a => a.SourcePressId).HasMaxLength(ArchiveAsset.KeyLength);
        asset.Property(a => a.DepositedBy).HasMaxLength(ArchiveAsset.KeyLength);
        asset.Property(a => a.DepositRule).HasMaxLength(20);
        asset.Property(a => a.Failure).HasMaxLength(ArchiveAsset.ReasonLength);
        asset.Property(a => a.WithdrawnReason).HasMaxLength(ArchiveAsset.ReasonLength);
        asset.Property(a => a.SearchKey).HasMaxLength(ArchiveAsset.TextLength);
        // The idempotency key of a deposit: the same file version with the same content is one asset.
        asset.HasIndex(a => new { a.TenantId, a.CollectionId, a.SourceFileId, a.SourceVersion, a.Sha256 }).IsUnique();
        asset.HasIndex(a => a.DepositedAt);
        asset.HasIndex(a => new { a.TenantId, a.State });
    }
}

public sealed class ActivityConfiguration : IEntityTypeConfiguration<ActivityEntry>
{
    public void Configure(EntityTypeBuilder<ActivityEntry> entry)
    {
        entry.ToTable("activity");
        entry.Property(e => e.Id).ValueGeneratedNever();
        entry.Property(e => e.Kind).HasMaxLength(ActivityEntry.KindLength);
        entry.Property(e => e.UserId).HasMaxLength(ActivityEntry.PersonLength);
        entry.Property(e => e.UserTenantId).HasMaxLength(ActivityEntry.PersonLength);
        entry.Property(e => e.ActingUserId).HasMaxLength(ActivityEntry.PersonLength);
        entry.Property(e => e.RequestId).HasMaxLength(ActivityEntry.PersonLength);
        entry.Property(e => e.Detail).HasMaxLength(ActivityEntry.DetailLength);
        entry.HasIndex(e => e.At);
        entry.HasIndex(e => e.AssetId);
        entry.HasIndex(e => e.CollectionId);
    }
}

public sealed class TermMappingConfiguration : IEntityTypeConfiguration<TermMapping>
{
    public void Configure(EntityTypeBuilder<TermMapping> mapping)
    {
        mapping.ToTable("term_mappings");
        mapping.Property(m => m.Id).ValueGeneratedNever();
        mapping.Property(m => m.Kind).HasMaxLength(20);
        mapping.Property(m => m.ArchiveKey).HasMaxLength(TermMapping.KeyLength);
        mapping.Property(m => m.NameKey).HasMaxLength(TermMapping.NameLength);
        mapping.Property(m => m.Name).HasMaxLength(TermMapping.NameLength);
        mapping.Property(m => m.Language).HasMaxLength(20);
        mapping.Property(m => m.SameAs).HasMaxLength(TermMapping.SameAsLength);
        mapping.Property(m => m.SourceTenants).HasMaxLength(TermMapping.SourceTenantsLength);
        // One mapping per concept name and language; two deposits naming a new concept at once collide here and the loser looks again.
        mapping.HasIndex(m => new { m.TenantId, m.Kind, m.NameKey, m.Language }).IsUnique();
        mapping.HasIndex(m => new { m.TenantId, m.ArchiveKey }).IsUnique();
    }
}
