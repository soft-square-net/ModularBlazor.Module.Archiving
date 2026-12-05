using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Modules.Archiving.Core.RecordAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Events;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Records;

namespace soft.square.net.WebApi.Modules.Archiving.UnitTests.UseCases;

/// <summary>Content's live-version events become records and snapshots; the public version is read at once.</summary>
public class ContentPostHandlerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly IArchiveStore _store = Substitute.For<IArchiveStore>();
    private readonly IContentReader _content = Substitute.For<IContentReader>();
    private readonly TestClock _clock = new();
    private readonly List<ArchiveRecord> _records = [];
    private readonly List<ArchiveSnapshot> _snapshots = [];

    public ContentPostHandlerTests()
    {
        _store.RecordByPostAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(call => _records.FirstOrDefault(r => r.PostId == call.Arg<int>()));
        _store.RecordAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(call => _records.FirstOrDefault(r => r.Id == call.Arg<Guid>()));
        _store.SnapshotAsync(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(call => _snapshots.FirstOrDefault(s => s.RecordId == call.ArgAt<Guid>(0) && s.Number == call.ArgAt<int>(1)));
        _store.When(s => s.Add(Arg.Any<ArchiveRecord>())).Do(call => _records.Add(call.Arg<ArchiveRecord>()));
        _store.When(s => s.Add(Arg.Any<ArchiveSnapshot>())).Do(call => _snapshots.Add(call.Arg<ArchiveSnapshot>()));
    }

    private ContentPostHandler Handler => new(_store, _content, _clock, NullLogger<ContentPostHandler>.Instance);

    private static IntegrationEnvelope Envelope(string type, object data) => new(Guid.NewGuid(), type, "acme", "post:42", TestClock.Start,
        "c-1", "content", JsonSerializer.SerializeToElement(data, IntegrationEnvelope.JsonOptions));

    private static object Publication(int version, string change = "published", string title = "افتتاح الخط الرابع") => new
    {
        postId = 42, publicId = "p-42", version, change, postKind = "post.news", title, pressId = "press-1", primaryCategoryId = "press-1-7",
        categories = new[] { "press-1-7" }, unitId = (Guid?)null, unitPath = "/org/news", publicPath = "/api/content/public/p-42",
        permalink = "/news/2026/11/20/p-42", addresses = Array.Empty<object>(), redirectsFrom = Array.Empty<object>(), languages = new[] { "en" },
        ownerId = "u-1", writerIds = new[] { "u-1" }, publishedAt = TestClock.Start, updatedAt = TestClock.Start.AddMinutes(version), by = "desk-1"
    };

    [Fact]
    public async Task APublicationIsSnapshottedWithItsPublicVersion()
    {
        _content.ReadPublishedAsync("p-42", Arg.Any<CancellationToken>()).Returns("{\"title\":\"افتتاح الخط الرابع\"}");

        await Handler.HandleAsync(Envelope(ArchivingEvents.PostPublished, Publication(1)), Ct);

        var record = _records.ShouldHaveSingleItem();
        record.State.ShouldBe(RecordState.Live);
        var snapshot = _snapshots.ShouldHaveSingleItem();
        snapshot.Kind.ShouldBe(SnapshotKinds.Published);
        snapshot.BodyStatus.ShouldBe(BodyStatus.Captured);
        snapshot.Body.ShouldContain("افتتاح");
        snapshot.Event.ShouldContain("\"postId\":42");
        snapshot.By.ShouldBe("desk-1");
        await _store.DidNotReceive().SaveAsync(Arg.Any<CancellationToken>()); // the platform saves with the inbox row
    }

    [Fact]
    public async Task UpdatesAddSnapshotsAndRepeatsAreDropped()
    {
        await Handler.HandleAsync(Envelope(ArchivingEvents.PostPublished, Publication(1)), Ct);
        await Handler.HandleAsync(Envelope(ArchivingEvents.PostUpdated, Publication(2, "republished", "عنوان جديد")), Ct);
        await Handler.HandleAsync(Envelope(ArchivingEvents.PostUpdated, Publication(2, "republished", "عنوان جديد")), Ct);

        _records.ShouldHaveSingleItem().Title.ShouldBe("عنوان جديد");
        _snapshots.Select(s => (s.Number, s.Kind)).ShouldBe([(1, "published"), (2, "republished")]);
        _snapshots.ShouldAllBe(s => s.BodyStatus == BodyStatus.Missing); // Content was not reachable
    }

    [Fact]
    public async Task ATakedownIsRecordedWithoutText()
    {
        await Handler.HandleAsync(Envelope(ArchivingEvents.PostPublished, Publication(1)), Ct);
        await Handler.HandleAsync(Envelope(ArchivingEvents.PostUnpublished, new
        {
            postId = 42, publicId = "p-42", version = 3, reason = "takedown", postKind = "post.news", pressId = "press-1", primaryCategoryId = "press-1-7",
            categories = new[] { "press-1-7" }, unitPath = "/org/news", publicPath = "/api/content/public/p-42", permalink = "/news/2026/11/20/p-42",
            addresses = Array.Empty<object>(), languages = Array.Empty<string>(), ownerId = "u-1", writerIds = Array.Empty<string>(),
            at = TestClock.Start.AddDays(1), by = "legal-1"
        }), Ct);

        _records.Single().State.ShouldBe(RecordState.TakenDown);
        var takedown = _snapshots.Last();
        takedown.Kind.ShouldBe(SnapshotKinds.Takedown);
        takedown.BodyStatus.ShouldBe(BodyStatus.None);
        await _content.Received(1).ReadPublishedAsync("p-42", Arg.Any<CancellationToken>()); // only for the live version
    }

    [Fact]
    public async Task AMissingTextIsCapturedOnlyForTheLatestLiveSnapshot()
    {
        await Handler.HandleAsync(Envelope(ArchivingEvents.PostPublished, Publication(1)), Ct);
        await Handler.HandleAsync(Envelope(ArchivingEvents.PostUpdated, Publication(2, "republished")), Ct);
        var record = _records.Single();
        _content.ReadPublishedAsync("p-42", Arg.Any<CancellationToken>()).Returns("{\"v\":2}");
        var capture = new CaptureSnapshotHandler(_store, _content, _clock);

        (await capture.Handle(new CaptureSnapshotCommand(record.Id, 1), Ct)).Status.ShouldBe(ResultStatus.Conflict);
        var latest = await capture.Handle(new CaptureSnapshotCommand(record.Id, 2), Ct);

        latest.Value.Body.ShouldBe("{\"v\":2}");
        await _store.Received(1).SaveAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SearchNormalizesTheTextAndRefusesOneLetter()
    {
        _store.SearchAsync(Arg.Any<RecordFilter>(), Arg.Any<CancellationToken>()).Returns(([], 0));
        var search = new SearchRecordsHandler(_store, Options.Create(new ArchivingOptions { MaxPageSize = 50 }));

        (await search.Handle(new SearchRecordsQuery("أ", null, null, null, null), Ct)).Status.ShouldBe(ResultStatus.Invalid);
        var page = await search.Handle(new SearchRecordsQuery("الإسكندرية", RecordState.Live, null, null, null, Page: 2, PageSize: 500), Ct);

        page.Value.PageSize.ShouldBe(50);
        await _store.Received(1).SearchAsync(Arg.Is<RecordFilter>(f => f.Text == "الاسكندريه" && f.State == RecordState.Live && f.Skip == 50 && f.Take == 50),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task EveryLanguagesHeadlineIsSearchable()
    {
        _content.ReadPublishedAsync("p-42", Arg.Any<CancellationToken>()).Returns(Core.PublicVersionRules.Body);

        await Handler.HandleAsync(Envelope(ArchivingEvents.PostPublished, Publication(1, title: "Penalties decide the derby")), Ct);

        var record = _records.ShouldHaveSingleItem();
        record.SearchKey.ShouldContain(SearchText.Normalize("ركلات الترجيح"));
        record.Headlines()["ar"].ShouldBe("ركلات الترجيح تحسم الديربي");
        record.Languages.ShouldBe("en ar");
        _snapshots.ShouldHaveSingleItem().Body.ShouldBe(Core.PublicVersionRules.Body);
    }

    [Fact]
    public async Task ACapturedTextIndexesTheRecordToo()
    {
        await Handler.HandleAsync(Envelope(ArchivingEvents.PostPublished, Publication(1)), Ct);
        var record = _records.Single();
        _content.ReadPublishedAsync("p-42", Arg.Any<CancellationToken>()).Returns(Core.PublicVersionRules.Body);

        await new CaptureSnapshotHandler(_store, _content, _clock).Handle(new CaptureSnapshotCommand(record.Id, 1), Ct);

        record.SearchKey.ShouldContain(SearchText.Normalize("ركلات الترجيح"));
    }
}
