using Bunit;
using soft.square.net.Module.Archiving.Pages;

namespace soft.square.net.Module.Archiving.Tests.Components;

public class CuratePageTests : ComponentTestBase
{
    private const string Id = "00000000-0000-0000-0000-0000000000a1";
    private const string Central = """{"mode":"Central","isCentral":true,"archiveTenant":"central","collections":1,"assets":1,"importing":0,"agreementsReadable":true}""";

    private static string Asset(string titles = """{"ar":"عنوان"}""") =>
        $$"""{"assets":[{"id":"{{Id}}","collectionId":"00000000-0000-0000-0000-0000000000c1","sourceTenantId":"acme","sourceFileId":"f","sourceVersion":1,"fileName":"photo.jpg","contentType":"image/jpeg","size":10,"state":1,"visibility":"organization","originalsOpen":true,"titles":{{titles}},"depositedAt":"2026-11-20T09:00:00+00:00"}],"total":1,"page":1,"pageSize":25}""";

    private const string Suggestion = """{"status":"done","message":null,"servedBy":"local","texts":[{"language":"ar","field":"description","value":"وصف مقترح","basis":"draft"},{"language":"en","field":"title","value":"A title","basis":"translation"}],"keywords":[{"name":"كرة القدم","language":"ar","archiveKey":"k-1","known":true},{"name":"Stadium","language":"en","archiveKey":null,"known":false}]}""";

    private IRenderedComponent<Curate> Open()
    {
        Gateway.Answers["/central/status"] = Central;
        Gateway.Answers["/central/catalog"] = Asset();
        var cut = Render<Curate>();
        cut.WaitForAssertion(() => cut.Markup.ShouldContain("Search"));
        cut.Find("input[type=search]").Change("photo");
        cut.Find("form").Submit();
        cut.WaitForAssertion(() => cut.Markup.ShouldContain("photo.jpg"));
        return cut;
    }

    [Fact]
    public void A_suggestion_is_shown_ticked_and_nothing_is_saved_until_apply()
    {
        Gateway.Answers[$"/assets/{Id}/describe"] = """{"jobId":"job1","servedBy":"local","note":null}""";
        Gateway.Answers[$"/assets/{Id}/describe/job1"] = Suggestion;
        var cut = Open();

        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Suggest with AI").Click();

        cut.WaitForAssertion(() => cut.Markup.ShouldContain("وصف مقترح"));
        cut.Markup.ShouldContain("new: will be flagged for the archivists");
        cut.FindAll("input[type=checkbox]").Count.ShouldBe(4);
        cut.FindAll("input[type=checkbox]").ShouldAllBe(c => c.HasAttribute("checked"));
        Gateway.Calls.ShouldNotContain(c => c.Path.EndsWith("/accept"));
    }

    [Fact]
    public void Apply_sends_only_what_stays_ticked()
    {
        Gateway.Answers[$"/assets/{Id}/describe"] = """{"jobId":"job1","servedBy":"local","note":null}""";
        Gateway.Answers[$"/assets/{Id}/describe/job1"] = Suggestion;
        Gateway.Answers[$"/assets/{Id}/describe/accept"] = $$"""{"summary":{"id":"{{Id}}","collectionId":"00000000-0000-0000-0000-0000000000c1","sourceTenantId":"acme","sourceFileId":"f","sourceVersion":1,"fileName":"photo.jpg","contentType":"image/jpeg","size":10,"state":1,"visibility":"organization","originalsOpen":true,"titles":{"ar":"عنوان"},"depositedAt":"2026-11-20T09:00:00+00:00"},"sha256":"x","descriptions":{},"keywords":[],"terms":[],"links":[],"allowedTenants":[],"depositedBy":"u","depositRule":"publish","canDownload":true}""";
        var cut = Open();
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Suggest with AI").Click();
        cut.WaitForAssertion(() => cut.Markup.ShouldContain("وصف مقترح"));

        cut.FindAll("input[type=checkbox]")[1].Change(false);   // leave out the English title
        cut.FindAll("input[type=checkbox]")[3].Change(false);   // and the new keyword (each change re-renders: find again)
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Apply the picked").Click();

        cut.WaitForAssertion(() => Gateway.Calls.ShouldContain(c => c.Path.EndsWith("/describe/accept")));
        using var body = System.Text.Json.JsonDocument.Parse(Gateway.Calls.Single(c => c.Path.EndsWith("/describe/accept")).Body!);
        var texts = body.RootElement.GetProperty("texts").EnumerateArray().ToList();
        texts.Count.ShouldBe(1);                                               // the English title was left out
        texts[0].GetProperty("language").GetString().ShouldBe("ar");
        texts[0].GetProperty("description").GetString().ShouldBe("وصف مقترح");
        body.RootElement.GetProperty("keywords").EnumerateArray().Select(k => k.GetProperty("name").GetString()).ShouldBe(["كرة القدم"]);   // not "Stadium"
    }

    [Fact]
    public void A_failed_job_says_so_and_offers_nothing_to_apply()
    {
        Gateway.Answers[$"/assets/{Id}/describe"] = """{"jobId":"job1","servedBy":"local","note":null}""";
        Gateway.Answers[$"/assets/{Id}/describe/job1"] = """{"status":"failed","message":"No model is available.","servedBy":null,"texts":[],"keywords":[]}""";
        var cut = Open();

        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Suggest with AI").Click();

        cut.WaitForAssertion(() => cut.Markup.ShouldContain("No model is available."));
        cut.FindAll("button").ShouldNotContain(b => b.TextContent.Trim() == "Apply the picked");
    }

    [Fact]
    public void A_file_that_is_not_stored_cannot_be_described()
    {
        Gateway.Answers["/central/status"] = Central;
        Gateway.Answers["/central/catalog"] = Asset().Replace("\"state\":1", "\"state\":0");
        var cut = Render<Curate>();
        cut.WaitForAssertion(() => cut.Markup.ShouldContain("Search"));
        cut.Find("form").Submit();
        cut.WaitForAssertion(() => cut.Markup.ShouldContain("photo.jpg"));

        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Suggest with AI").HasAttribute("disabled").ShouldBeTrue();
    }
}
