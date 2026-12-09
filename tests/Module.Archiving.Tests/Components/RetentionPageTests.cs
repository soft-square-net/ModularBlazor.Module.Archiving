using Bunit;
using soft.square.net.Module.Archiving.Pages;

namespace soft.square.net.Module.Archiving.Tests.Components;

public class RetentionPageTests : ComponentTestBase
{
    private const string CentralOn = """{"mode":"Central","isCentral":true,"archiveTenant":"central","collections":1,"assets":2,"importing":0,"organizationReadable":true}""";
    private const string ConnectorMode = """{"mode":"Connector","isCentral":false,"archiveTenant":"acme","collections":0,"assets":0,"importing":0,"organizationReadable":false}""";

    private const string Purge = """{"id":"00000000-0000-0000-0000-0000000000f1","assetId":"00000000-0000-0000-0000-0000000000a1","collectionId":"00000000-0000-0000-0000-0000000000c1","ownerTenantId":"acme","fileName":"old-photo.jpg","size":2048,"source":"retention","reason":"Retention: kept 7 year(s) after its last publication.","state":"Requested","needsWorkflow":false,"ownerApproved":true,"centralApproved":false,"workflowApproved":true,"requestedBy":"system","requestedAt":"2026-11-20T09:00:00+00:00"}""";

    private void SeedCentral()
    {
        Gateway.Answers["/central/status"] = CentralOn;
        Gateway.Answers["/central/purges"] = $$"""{"requests":[{{Purge}}],"total":1,"page":1,"pageSize":100}""";
        Gateway.Answers["/central/holds"] = """[{"id":"00000000-0000-0000-0000-0000000000b1","assetId":"00000000-0000-0000-0000-0000000000a2","collectionId":"00000000-0000-0000-0000-0000000000c1","case":"case-12","reason":"court order","inStorage":true,"placedBy":"legal","placedAt":"2026-11-20T09:00:00+00:00","active":true}]""";
        Gateway.Answers["/central/collections"] = """[{"id":"00000000-0000-0000-0000-0000000000c1","sourceTenantId":"acme","name":"Acme","defaultVisibility":"organization","usedBytes":0,"assets":2,"stored":2,"importing":0,"failed":0,"withdrawn":0,"state":"Active","createdAt":"2026-11-20T09:00:00+00:00"}]""";
        Gateway.Answers["/central/retention"] = """[{"collectionId":"00000000-0000-0000-0000-0000000000c1","keepYears":7,"enabled":true,"setBy":"m"}]""";
    }

    [Fact]
    public void The_central_unit_sees_the_requests_the_holds_and_the_policies()
    {
        SeedCentral();
        var cut = Render<Retention>();
        cut.WaitForAssertion(() => cut.Markup.ShouldContain("old-photo.jpg"));
        cut.Markup.ShouldContain("Raised by a retention policy");
        cut.Markup.ShouldContain("case-12");
        cut.Markup.ShouldContain("court order");
        cut.Find("input[type=number]").GetAttribute("value").ShouldBe("7");
    }

    [Fact]
    public void Approving_a_purge_posts_the_central_approval_and_reloads()
    {
        SeedCentral();
        Gateway.Answers["/approve"] = Purge;
        var cut = Render<Retention>();
        cut.WaitForAssertion(() => cut.Markup.ShouldContain("old-photo.jpg"));

        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Approve").Click();

        cut.WaitForAssertion(() => Gateway.Calls.ShouldContain(c => c.Method == HttpMethod.Post && c.Path.EndsWith("/purges/00000000-0000-0000-0000-0000000000f1/approve")));
    }

    [Fact]
    public void Releasing_a_hold_calls_the_release_endpoint()
    {
        SeedCentral();
        Gateway.Answers["/holds/00000000-0000-0000-0000-0000000000b1"] = """{"id":"00000000-0000-0000-0000-0000000000b1","assetId":"00000000-0000-0000-0000-0000000000a2","collectionId":"00000000-0000-0000-0000-0000000000c1","case":"case-12","reason":"court order","inStorage":true,"placedBy":"legal","placedAt":"2026-11-20T09:00:00+00:00","active":false}""";
        var cut = Render<Retention>();
        cut.WaitForAssertion(() => cut.Markup.ShouldContain("case-12"));

        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Release").Click();

        cut.WaitForAssertion(() => Gateway.Calls.ShouldContain(c => c.Method == HttpMethod.Delete && c.Path.EndsWith("/holds/00000000-0000-0000-0000-0000000000b1")));
    }

    [Fact]
    public void A_publication_sees_the_requests_for_its_files_and_the_notices_it_sent()
    {
        Gateway.Answers["/central/status"] = ConnectorMode;
        Gateway.Answers["/connector/purges"] = $"[{Purge}]";
        Gateway.Answers["/connector/notices"] = """{"notices":[{"id":"00000000-0000-0000-0000-0000000000e1","kind":"withdrawn","sourceFileId":"file-1","reason":"legal","state":"Pending","attempts":1,"lastError":"centre unreachable","createdAt":"2026-11-20T09:00:00+00:00","applied":0}],"total":1,"page":1,"pageSize":50}""";
        var cut = Render<Retention>();
        cut.WaitForAssertion(() => cut.Markup.ShouldContain("old-photo.jpg"));
        cut.Markup.ShouldContain("centre unreachable");
        cut.Markup.ShouldContain("file-1");
        cut.Markup.ShouldNotContain("Legal holds");
    }

    [Fact]
    public void The_owner_approves_its_files_purge_through_the_connector()
    {
        Gateway.Answers["/central/status"] = ConnectorMode;
        Gateway.Answers["/connector/purges"] = $$"""[{{Purge.Replace("\"ownerApproved\":true", "\"ownerApproved\":false")}}]""";
        Gateway.Answers["/connector/notices"] = """{"notices":[],"total":0,"page":1,"pageSize":50}""";
        Gateway.Answers["/approve"] = Purge;
        var cut = Render<Retention>();
        cut.WaitForAssertion(() => cut.Markup.ShouldContain("old-photo.jpg"));

        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Approve").Click();

        cut.WaitForAssertion(() => Gateway.Calls.ShouldContain(c => c.Method == HttpMethod.Post && c.Path == "/api/archiving/connector/purges/00000000-0000-0000-0000-0000000000f1/approve"));
    }
}
