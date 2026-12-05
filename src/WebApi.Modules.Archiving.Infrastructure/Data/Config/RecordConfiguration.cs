using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using soft.square.net.WebApi.Modules.Archiving.Core.RecordAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data.Config;

public sealed class RecordConfiguration : IEntityTypeConfiguration<ArchiveRecord>
{
    public void Configure(EntityTypeBuilder<ArchiveRecord> record)
    {
        record.ToTable("records");
        record.Property(r => r.Id).ValueGeneratedNever();
        record.Property(r => r.PublicId).HasMaxLength(ArchiveRecord.PublicIdLength);
        record.Property(r => r.Title).HasMaxLength(ArchiveRecord.TitleLength);
        record.Property(r => r.PostKind).HasMaxLength(ArchiveRecord.KeyLength);
        record.Property(r => r.PressId).HasMaxLength(ArchiveRecord.KeyLength);
        record.Property(r => r.PrimaryCategoryId).HasMaxLength(ArchiveRecord.KeyLength);
        record.Property(r => r.Categories).HasMaxLength(ArchiveRecord.ListLength);
        record.Property(r => r.UnitPath).HasMaxLength(ArchiveRecord.PathLength);
        record.Property(r => r.Permalink).HasMaxLength(ArchiveRecord.PathLength);
        record.Property(r => r.Languages).HasMaxLength(ArchiveRecord.KeyLength);
        record.Property(r => r.Texts).HasMaxLength(ArchiveRecord.SearchLength);
        record.Property(r => r.Addresses).HasMaxLength(ArchiveRecord.ListLength);
        record.Property(r => r.SearchKey).HasMaxLength(ArchiveRecord.SearchLength);
        record.Property(r => r.State).HasConversion<string>().HasMaxLength(DataSchemaConstants.EnumLength);
        // One record per post; a second delivery racing the first collides here and is retried.
        record.HasIndex(r => new { r.TenantId, r.PostId }).IsUnique();
        record.HasIndex(r => r.ChangedAt);
        record.HasIndex(r => r.FirstPublishedAt);
    }
}

public sealed class SnapshotConfiguration : IEntityTypeConfiguration<ArchiveSnapshot>
{
    public void Configure(EntityTypeBuilder<ArchiveSnapshot> snapshot)
    {
        snapshot.ToTable("snapshots");
        snapshot.Property(s => s.Id).ValueGeneratedNever();
        snapshot.Property(s => s.Kind).HasMaxLength(ArchiveSnapshot.KindLength);
        snapshot.Property(s => s.Title).HasMaxLength(ArchiveRecord.TitleLength);
        snapshot.Property(s => s.By).HasMaxLength(ArchiveSnapshot.ByLength);
        snapshot.Property(s => s.BodyHash).HasMaxLength(ArchiveSnapshot.HashLength);
        snapshot.Property(s => s.BodyStatus).HasConversion<string>().HasMaxLength(DataSchemaConstants.EnumLength);
        // Event and Body are unbounded texts (a published document can be large): text, nvarchar(max), longtext, NCLOB.
        snapshot.HasIndex(s => new { s.TenantId, s.RecordId, s.Number }).IsUnique();
    }
}

/// <summary>Column sizes shared by the mappings.</summary>
public static class DataSchemaConstants
{
    /// <summary>An enum stored by name.</summary>
    public const int EnumLength = 32;
}
