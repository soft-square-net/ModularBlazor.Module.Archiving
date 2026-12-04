using soft.square.net.WebApi.Modules.Archiving.Core.RecordAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.UnitTests.Core;

public class RecordRules
{
    private static readonly DateTimeOffset Now = TestClock.Start;

    private static ArchiveRecord.Live Live(int version, string title = "افتتاح الخط الرابع", DateTimeOffset? at = null) =>
        new(42, "p-42", version, title, "post.news", "press-1", "press-1-7", ["press-1-7", "press-1-9"], "/org/news", "/news/2026/11/20/p-42",
            ["en"], at ?? Now, at ?? Now);

    [Fact]
    public void APublishedPostIsLiveWithItsFirstSnapshot()
    {
        var record = ArchiveRecord.Start(42, "p-42", Now);

        record.Published(Live(3), Now).ShouldBeTrue();

        record.State.ShouldBe(RecordState.Live);
        record.Snapshots.ShouldBe(1);
        record.PostVersion.ShouldBe(3);
        record.Categories.ShouldBe("press-1-7 press-1-9");
        record.SearchKey.ShouldContain("افتتاح الخط الرابع");
        var snapshot = ArchiveSnapshot.Take(record, SnapshotKinds.Published, record.Title, "ana", Now, "{}");
        snapshot.Number.ShouldBe(1);
        snapshot.BodyStatus.ShouldBe(BodyStatus.Missing);
    }

    [Fact]
    public void AnOlderOrRepeatedEventChangesNothing()
    {
        var record = ArchiveRecord.Start(42, "p-42", Now);
        record.Published(Live(5), Now);

        record.Published(Live(5, "again"), Now).ShouldBeFalse();
        record.Published(Live(4, "older"), Now).ShouldBeFalse();

        record.Title.ShouldBe("افتتاح الخط الرابع");
        record.Snapshots.ShouldBe(1);
    }

    [Fact]
    public void ATakedownKeepsTheTitleAndThePathThatIsGone()
    {
        var record = ArchiveRecord.Start(42, "p-42", Now);
        record.Published(Live(1), Now);

        record.Removed(new ArchiveRecord.Removal(42, "p-42", 2, true, "post.news", "press-1", "press-1-7", ["press-1-7"], null, null, [], Now.AddDays(1)),
            Now.AddDays(1)).ShouldBeTrue();

        record.State.ShouldBe(RecordState.TakenDown);
        record.Permalink.ShouldBe("/news/2026/11/20/p-42");
        record.Title.ShouldBe("افتتاح الخط الرابع");
        record.Snapshots.ShouldBe(2);
        ArchiveSnapshot.Take(record, SnapshotKinds.Takedown, record.Title, "desk", Now, "{}").BodyStatus.ShouldBe(BodyStatus.None);
    }

    [Fact]
    public void ASnapshotKeepsItsTextOnce()
    {
        var record = ArchiveRecord.Start(42, "p-42", Now);
        record.Published(Live(1), Now);
        var snapshot = ArchiveSnapshot.Take(record, SnapshotKinds.Published, record.Title, "ana", Now, "{}");

        snapshot.Capture("{\"title\":\"x\"}", Now);

        snapshot.BodyStatus.ShouldBe(BodyStatus.Captured);
        snapshot.BodyHash!.Length.ShouldBe(64);
        Should.Throw<DomainException>(() => snapshot.Capture("{\"title\":\"y\"}", Now));
    }

    [Theory]
    [InlineData("الأخبار", "الاخبار")]
    [InlineData("مُحَمَّد", "محمد")]
    [InlineData("مكتبة  الإسكندريّة", "مكتبه الاسكندريه")]
    [InlineData("مستشفى", "مستشفي")]
    [InlineData("عام ٢٠٢٦", "عام 2026")]
    [InlineData("Cairo-Metro_Line", "cairo metro line")]
    [InlineData("كـــتاب", "كتاب")]
    public void SearchTextIsNormalized(string text, string expected) => SearchText.Normalize(text).ShouldBe(expected);
}
