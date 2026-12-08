using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Contracts.Lookups;
using soft.square.net.WebApi.Modules.Archiving.Core.RecordAggregate;
using soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data;

namespace soft.square.net.WebApi.Modules.Archiving.Web.Lookups;

/// <summary>
/// The module's lookups, served by the host under <c>/api/archiving/lookups/{name}</c> from the tenant's database:
/// <list type="bullet">
/// <item><c>archiving.records</c>: the archive's records (one per post that was ever published), for references to an
/// archived post (a restore, a legal hold, a report): see <see cref="Records"/>.</item>
/// <item><c>archiving.snapshots</c>: a record's snapshots, newest first; a cascade under a record
/// (<c>?parent={recordId}</c>): see <see cref="Snapshots"/>.</item>
/// </list>
/// Both need <see cref="ArchivingPermissions.View"/>, as the module's own read endpoints do: the archive keeps posts
/// that are no longer public (taken down for a legal reason) and who changed them. The policies and legal holds of the
/// next phases are not stored yet, so they have no lookup; they get one when they have a table.
/// </summary>
public sealed class ArchivingLookups : ILookupModule
{
    /// <summary>
    /// Key = the record id (what <c>GET /api/archiving/records/{id}</c> takes), text = the post's working title, marked
    /// when the post is no longer live (in Arabic for <c>ar</c>). Search runs on the title, every language's headline and
    /// summary (so an Arabic headline finds it), the public id and the last link. Newest change first. Filters: state,
    /// kind (from <c>dynamicfields.post-kinds</c>), press (<c>content.presses</c>), primary category
    /// (<c>content.categories</c>) and the last time it went live.
    /// </summary>
    public const string Records = "records";

    /// <summary>
    /// Key = the snapshot id, text = the title it had then. Cascades under a record (<see cref="Records"/>), newest
    /// first. Columns: its number, kind, time, post version and whether the published text is kept. The user who made
    /// the change is not sent.
    /// </summary>
    public const string Snapshots = "snapshots";

    /// <summary>The lookups that archive filters pick values from (catalog keys of other modules).</summary>
    public const string PostKindsLookup = "dynamicfields.post-kinds";
    public const string PressesLookup = "content.presses";
    public const string CategoriesLookup = "content.categories";

    /// <summary>The marks added to a record whose post is no longer live, per culture.</summary>
    public const string UnpublishedEn = " (unpublished)", UnpublishedAr = " (أُلغي نشره)";
    public const string TakenDownEn = " (taken down)", TakenDownAr = " (محذوف من النشر)";

    public void Register(ILookupBuilder lookups)
    {
        lookups.For<ArchiveRecord>(Records)
            .Label("Archived posts", "Every post the archive keeps, live or taken down, newest change first.")
            .Key(r => r.Id)
            .Text(r => r.State == RecordState.Live ? r.Title
                : r.State == RecordState.TakenDown ? r.Title + TakenDownEn : r.Title + UnpublishedEn)
            .Text("ar", r => r.State == RecordState.Live ? r.Title
                : r.State == RecordState.TakenDown ? r.Title + TakenDownAr : r.Title + UnpublishedAr)
            .SearchOn(nameof(ArchiveRecord.Title), nameof(ArchiveRecord.Texts), nameof(ArchiveRecord.PublicId), nameof(ArchiveRecord.Permalink))
            .OrderBy(r => r.ChangedAt, descending: true)
            .FilterOn(nameof(ArchiveRecord.State), "State")
            .FilterOn(nameof(ArchiveRecord.PostKind), "Kind", PostKindsLookup)
            .FilterOn(nameof(ArchiveRecord.PressId), "Press", PressesLookup)
            .FilterOn(nameof(ArchiveRecord.PrimaryCategoryId), "Category", CategoriesLookup)
            .FilterOn(nameof(ArchiveRecord.LastPublishedAt), "Last published")
            .Columns(nameof(ArchiveRecord.PostId), nameof(ArchiveRecord.PublicId), nameof(ArchiveRecord.State),
                nameof(ArchiveRecord.PrimaryCategoryId), nameof(ArchiveRecord.Permalink), nameof(ArchiveRecord.LastPublishedAt),
                nameof(ArchiveRecord.Snapshots))
            .Permission(ArchivingPermissions.View)
            .Source(services => Db(services).Records.AsNoTracking());

        lookups.For<ArchiveSnapshot>(Snapshots)
            .Label("Archive snapshots", "One archived post's snapshots, newest first; pick the post first.")
            .Key(s => s.Id)
            .Text(s => s.Title)
            .SearchOn(nameof(ArchiveSnapshot.Title), nameof(ArchiveSnapshot.Kind))
            .ParentField(nameof(ArchiveSnapshot.RecordId))
            .OrderBy(s => s.Number, descending: true)
            .FilterOn(nameof(ArchiveSnapshot.RecordId), "Post", "archiving." + Records)
            .FilterOn(nameof(ArchiveSnapshot.Kind), "Kind")
            .FilterOn(nameof(ArchiveSnapshot.At), "At")
            .Columns(nameof(ArchiveSnapshot.RecordId), nameof(ArchiveSnapshot.Number), nameof(ArchiveSnapshot.Kind),
                nameof(ArchiveSnapshot.At), nameof(ArchiveSnapshot.PostVersion), nameof(ArchiveSnapshot.BodyStatus))
            .Permission(ArchivingPermissions.View)
            .Source(services => Db(services).Snapshots.AsNoTracking());
    }

    private static ArchivingDbContext Db(IServiceProvider services) => services.GetRequiredService<ArchivingDbContext>();
}
