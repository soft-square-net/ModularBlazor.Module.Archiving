using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Modules.Archiving.Core.RecordAggregate;
using soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Records;

namespace soft.square.net.WebApi.Modules.Archiving.IntegrationTests.Data;

/// <summary>The archive store on a real (SQLite) database: Arabic search, one record per post, snapshot order, tenants.</summary>
public sealed class ArchiveStoreTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset Start = new(2026, 11, 20, 9, 0, 0, TimeSpan.Zero);
    private readonly ArchivingDatabase _db = new();

    public void Dispose() => _db.Dispose();

    private static ArchiveRecord.Live Live(int postId, int version, string title, params string[] categories) =>
        new(postId, $"p-{postId}", version, title, "post.news", "press-1", categories.FirstOrDefault() ?? "press-1-1", categories, "/org/news",
            $"/news/p-{postId}", ["ar"], Start, Start.AddMinutes(version));

    private async Task<ArchiveRecord> PublishAsync(string tenant, int postId, string title, int snapshots = 1, params string[] categories)
    {
        await using var context = _db.For(tenant);
        var store = new ArchiveStore(context);
        var record = ArchiveRecord.Start(postId, $"p-{postId}", Start);
        store.Add(record);
        for (var v = 1; v <= snapshots; v++)
        {
            record.Published(Live(postId, v, title, categories), Start.AddMinutes(postId * 10 + v));
            store.Add(ArchiveSnapshot.Take(record, v == 1 ? SnapshotKinds.Published : SnapshotKinds.Republished, title, "desk-1",
                Start.AddMinutes(v), "{}"));
        }
        await store.SaveAsync(Ct);
        return record;
    }

    private static RecordFilter Filter(string? text = null, RecordState? state = null, string? category = null) =>
        new(text is null ? null : SearchText.Normalize(text), state, null, null, category, 0, 20);

    [Fact]
    public async Task ArabicSearchIgnoresHamzaHarakatAndTaMarbuta()
    {
        await PublishAsync("acme", 1, "إفتتاح المدرسة الجديدة");
        await PublishAsync("acme", 2, "مباراة القمة");

        await using var context = _db.For("acme");
        var store = new ArchiveStore(context);

        var (found, total) = await store.SearchAsync(Filter("افتتاح المدرسه"), Ct);
        total.ShouldBe(1);
        found.ShouldHaveSingleItem().PostId.ShouldBe(1);

        (await store.SearchAsync(Filter("الْمَدْرَسَة"), Ct)).Total.ShouldBe(1);
        (await store.SearchAsync(Filter("المدرسة القمة"), Ct)).Total.ShouldBe(0); // every word must match
    }

    [Fact]
    public async Task SearchFiltersByStateAndCategoryNewestFirst()
    {
        await PublishAsync("acme", 1, "أول", 1, "press-1-7");
        await PublishAsync("acme", 2, "ثاني", 1, "press-1-8");
        await PublishAsync("acme", 3, "ثالث", 1, "press-1-7");

        await using var context = _db.For("acme");
        var store = new ArchiveStore(context);
        var (found, total) = await store.SearchAsync(Filter(category: "press-1-7"), Ct);
        total.ShouldBe(2);
        found.Select(r => r.PostId).ShouldBe([3, 1]);
        (await store.SearchAsync(Filter(state: RecordState.TakenDown), Ct)).Total.ShouldBe(0);
    }

    [Fact]
    public async Task OnePostHasOneRecordPerTenant()
    {
        await PublishAsync("acme", 7, "خبر");
        await PublishAsync("globex", 7, "خبر"); // another tenant: allowed

        await Should.ThrowAsync<DbUpdateException>(() => PublishAsync("acme", 7, "خبر مكرر"));

        await using var context = _db.For("globex");
        (await new ArchiveStore(context).SearchAsync(Filter(), Ct)).Total.ShouldBe(1);
    }

    [Fact]
    public async Task SnapshotsAreListedNewestFirstAndRead()
    {
        var record = await PublishAsync("acme", 5, "خبر", snapshots: 3);

        await using var context = _db.For("acme");
        var store = new ArchiveStore(context);
        (await store.SnapshotsAsync(record.Id, Ct)).Select(s => s.Number).ShouldBe([3, 2, 1]);
        (await store.SnapshotAsync(record.Id, 2, Ct)).ShouldNotBeNull().Kind.ShouldBe(SnapshotKinds.Republished);
        (await store.RecordByPostAsync(5, Ct)).ShouldNotBeNull().Snapshots.ShouldBe(3);
    }

    [Fact]
    public async Task ARecordStagedInTheSameUnitOfWorkIsFound()
    {
        await using var context = _db.For("acme");
        var store = new ArchiveStore(context);
        store.Add(ArchiveRecord.Start(9, "p-9", Start));

        (await store.RecordByPostAsync(9, Ct)).ShouldNotBeNull().PublicId.ShouldBe("p-9");
    }

    [Fact]
    public async Task APostIsFoundByItsArabicHeadline()
    {
        await using (var context = _db.For("acme"))
        {
            var store = new ArchiveStore(context);
            var record = ArchiveRecord.Start(4, "p-4", Start);
            record.Published(Live(4, 1, "Penalties decide the derby"), Start);
            var version = """{"en":{"publicId":"p-4","language":"en","originalLanguage":"en","languages":["ar"],"document":{"content":{"headline":"Penalties decide the derby"}}},"ar":{"publicId":"p-4","language":"ar","document":{"content":{"headline":"ركلات الترجيح تحسم الديربي"}}}}""";
            record.Indexed(PublicVersion.Read(version));
            store.Add(record);
            await store.SaveAsync(Ct);
        }

        await using var read = _db.For("acme");
        var archive = new ArchiveStore(read);
        (await archive.SearchAsync(Filter("ركلات الترجيح"), Ct)).Records.ShouldHaveSingleItem().PostId.ShouldBe(4);
        (await archive.SearchAsync(Filter("penalties"), Ct)).Total.ShouldBe(1);
        (await archive.RecordByPostAsync(4, Ct))!.Headlines()["ar"].ShouldBe("ركلات الترجيح تحسم الديربي");
    }
}
