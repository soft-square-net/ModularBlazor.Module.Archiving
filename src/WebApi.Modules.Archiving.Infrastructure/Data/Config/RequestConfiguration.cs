using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.RequestAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data.Config;

public sealed class AccessRequestConfiguration : IEntityTypeConfiguration<AccessRequest>
{
    public void Configure(EntityTypeBuilder<AccessRequest> request)
    {
        request.ToTable("access_requests");
        request.Property(r => r.Id).ValueGeneratedNever();
        request.Property(r => r.FileName).HasMaxLength(AccessRequest.NameLength);
        request.Property(r => r.OwnerTenantId).HasMaxLength(AccessRequest.TenantLength);
        request.Property(r => r.RequesterTenantId).HasMaxLength(AccessRequest.TenantLength);
        request.Property(r => r.RequesterUserId).HasMaxLength(AccessRequest.PersonLength);
        request.Property(r => r.ActingUserId).HasMaxLength(AccessRequest.PersonLength);
        request.Property(r => r.Reason).HasMaxLength(AccessRequest.ReasonLength);
        request.Property(r => r.State).HasConversion<string>().HasMaxLength(DataSchemaConstants.EnumLength);
        request.Property(r => r.OwnerStep).HasConversion<string>().HasMaxLength(DataSchemaConstants.EnumLength);
        request.Property(r => r.CentralStep).HasConversion<string>().HasMaxLength(DataSchemaConstants.EnumLength);
        request.Property(r => r.OwnerBy).HasMaxLength(AccessRequest.PersonLength);
        request.Property(r => r.OwnerNote).HasMaxLength(AccessRequest.NoteLength);
        request.Property(r => r.CentralBy).HasMaxLength(AccessRequest.PersonLength);
        request.Property(r => r.CentralNote).HasMaxLength(AccessRequest.NoteLength);
        request.Property(r => r.EndedBy).HasMaxLength(AccessRequest.PersonLength);
        request.Property(r => r.EndReason).HasMaxLength(AccessRequest.NoteLength);
        request.Property(r => r.RunId).HasMaxLength(AccessRequest.RunIdLength);
        // Two decisions at once (the page and a workflow, the owner and a cancel): the second save finds a newer version and is told to look again.
        request.Property(r => r.Version).IsConcurrencyToken();
        request.HasIndex(r => new { r.TenantId, r.AssetId, r.RequesterTenantId, r.State });
        request.HasIndex(r => new { r.TenantId, r.OwnerTenantId, r.State });
        request.HasIndex(r => new { r.TenantId, r.State, r.CreatedAt });
    }
}

public sealed class RequestOccurrenceConfiguration : IEntityTypeConfiguration<RequestOccurrence>
{
    public void Configure(EntityTypeBuilder<RequestOccurrence> occurrence)
    {
        occurrence.ToTable("request_occurrences");
        occurrence.HasKey(o => o.Id);
        occurrence.Property(o => o.Id).HasMaxLength(64).ValueGeneratedNever();
        occurrence.Property(o => o.Event).HasMaxLength(64);
        // Of two confirmations of a start at once, one stores its run id and the other finds the row changed.
        occurrence.Property(o => o.RunId).HasMaxLength(AccessRequest.RunIdLength).IsConcurrencyToken();
        occurrence.HasIndex(o => new { o.TenantId, o.RequestId });
    }
}

public sealed class RequestCommandConfiguration : IEntityTypeConfiguration<RequestCommand>
{
    public void Configure(EntityTypeBuilder<RequestCommand> command)
    {
        command.ToTable("request_commands");
        command.HasKey(c => c.Id);
        command.Property(c => c.Id).ValueGeneratedNever();
        command.Property(c => c.CommandId).HasMaxLength(128);
        command.Property(c => c.RequestHash).HasMaxLength(128);
        command.Property(c => c.Response).HasMaxLength(2000);
        // One row per command id: a second apply of the same command is a replay.
        command.HasIndex(c => new { c.TenantId, c.CommandId }).IsUnique();
    }
}

public sealed class RequestNoticeConfiguration : IEntityTypeConfiguration<RequestNotice>
{
    public void Configure(EntityTypeBuilder<RequestNotice> notice)
    {
        notice.ToTable("request_notices");
        notice.Property(n => n.Id).ValueGeneratedNever();
        notice.Property(n => n.UserId).HasMaxLength(RequestNotice.PersonLength);
        notice.Property(n => n.FileName).HasMaxLength(RequestNotice.NameLength);
        notice.Property(n => n.State).HasMaxLength(RequestNotice.StateLength);
    }
}
