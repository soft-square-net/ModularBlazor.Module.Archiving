using soft.square.net.WebApi.Modules.Archiving.Core.RecordAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.UnitTests.Core;

/// <summary>What the archive reads out of a kept public version, and how it makes the post findable in every language.</summary>
public class PublicVersionRules
{
    private static readonly DateTimeOffset Now = TestClock.Start;

    /// <summary>One language's public read, shaped as Content's GET /public/{publicId}?culture= answers it.</summary>
    public static string Document(string language, string headline, string? description = null) =>
        "{\"id\":4,\"publicId\":\"p-4\",\"title\":\"Penalties decide the derby\",\"language\":\"" + language
        + "\",\"originalLanguage\":\"en\",\"languages\":[\"ar\"],\"canonicalPath\":\"/" + language + "/news/2026/12/04/p-4\","
        + "\"addresses\":[{\"culture\":\"en\",\"path\":\"/en/news/2026/12/04/p-4\"},{\"culture\":\"ar\",\"path\":\"/ar/news/2026/12/04/p-4\"}],"
        + "\"document\":{\"schemaId\":\"post.news\",\"content\":{\"headline\":\"" + headline + "\""
        + (description is null ? "" : ",\"description\":\"" + description + "\"") + ",\"keywords\":[\"3\"]}}}";

    public static string Body =>
        "{\"en\":" + Document("en", "Penalties decide the derby", "A late save") + ",\"ar\":" + Document("ar", "ركلات الترجيح تحسم الديربي", "تصدٍّ متأخر") + "}";

    [Fact]
    public void EveryLanguageIsRead()
    {
        var version = PublicVersion.Read(Body);

        version.Languages.ShouldBe(["en", "ar"]);
        version.Texts.Select(t => (t.Language, t.Headline, t.Summary)).ShouldBe(
            [("en", "Penalties decide the derby", "A late save"), ("ar", "ركلات الترجيح تحسم الديربي", "تصدٍّ متأخر")]);
        version.Addresses.ShouldBe(["/en/news/2026/12/04/p-4", "/ar/news/2026/12/04/p-4"]);
    }

    [Fact]
    public void ABodyKeptAsOneDocumentIsThatLanguage()
    {
        var version = PublicVersion.Read(Document("ar", "ركلات الترجيح"));

        version.Texts.ShouldHaveSingleItem().Language.ShouldBe("ar");
        version.Languages.ShouldBe(["en", "ar"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"v\":2}")]
    [InlineData("[1,2]")]
    public void AnythingElseReadsAsNothing(string? body) => PublicVersion.Read(body).IsEmpty.ShouldBeTrue();

    [Fact]
    public void TheArabicHeadlineIsSearchedAndKeptThroughLaterEvents()
    {
        var record = ArchiveRecord.Start(4, "p-4", Now);
        record.Published(new ArchiveRecord.Live(4, "p-4", 1, "Penalties decide the derby", "post.news", "press-1", "press-1-7", ["press-1-7"],
            null, "/news/2026/12/04/p-4", ["ar"], Now, Now), Now);

        record.Indexed(PublicVersion.Read(Body));

        record.SearchKey.ShouldContain(SearchText.Normalize("ركلات الترجيح"));
        record.SearchKey.ShouldContain(SearchText.Normalize("تصدٍّ متأخر"));
        record.Headlines().ShouldBe(new Dictionary<string, string> { ["en"] = "Penalties decide the derby", ["ar"] = "ركلات الترجيح تحسم الديربي" });
        record.Languages.ShouldBe("en ar");
        record.Addresses.ShouldBe("/en/news/2026/12/04/p-4 /ar/news/2026/12/04/p-4");

        // A later event whose public version could not be read keeps what the last one said.
        record.Published(new ArchiveRecord.Live(4, "p-4", 2, "Penalties decide it", "post.news", "press-1", "press-1-7", ["press-1-7"],
            null, "/news/2026/12/04/p-4", ["ar"], Now, Now), Now);
        record.SearchKey.ShouldContain(SearchText.Normalize("ركلات الترجيح"));
        record.SearchKey.ShouldContain("penalties decide it");
        record.Languages.ShouldBe("en ar");
    }

    [Fact]
    public void NothingReadChangesNothing()
    {
        var record = ArchiveRecord.Start(4, "p-4", Now);
        record.Indexed(PublicVersion.Read(Body));

        record.Indexed(PublicVersion.Empty);

        record.Headlines().Count.ShouldBe(2);
    }
}
