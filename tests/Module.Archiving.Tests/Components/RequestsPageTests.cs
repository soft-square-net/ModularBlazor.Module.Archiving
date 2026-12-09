using Bunit;
using soft.square.net.Module.Archiving.Pages;

namespace soft.square.net.Module.Archiving.Tests.Components;

public class RequestsPageTests : ComponentTestBase
{
    private const string Central = """{"mode":"Connector","isConnector":false,"tenantId":null,"collections":0,"assets":0,"importing":0,"agreementsReadable":true}""";
    private const string CentralOn = """{"mode":"Central","isConnector":false,"isCentral":true,"tenantId":"archive","collections":1,"assets":2,"importing":0,"agreementsReadable":true}""";
    private const string Id1 = "00000000-0000-0000-0000-0000000000a1";

    private static string Request(string id, string file, string state, string ownerStep, string centralStep, string? reason = "weekend edition") =>
        $$"""{"id":"{{id}}","assetId":"{{Id1}}","collectionId":"{{Id1}}","fileName":"{{file}}","ownerTenantId":"owner","requesterTenantId":"reader","requesterUserId":"u9","reason":"{{reason}}","state":"{{state}}","ownerStep":"{{ownerStep}}","centralStep":"{{centralStep}}","active":false,"expired":false,"createdAt":"2026-11-20T09:00:00+00:00","version":1}""";

    private static string Page(params string[] requests) => $$"""{"requests":[{{string.Join(",", requests)}}],"total":{{requests.Length}},"page":1,"pageSize":50}""";

    [Fact]
    public void A_publication_sees_what_it_asked_and_what_others_ask_of_its_files()
    {
        Gateway.Answers["/connector/status"] = ConnectorOn;
        Gateway.Answers["/central/status"] = Central.Replace("\"isConnector\":false", "\"isConnector\":false,\"isCentral\":false");
        Gateway.Answers["/connector/requests/mine"] = Page(Request("00000000-0000-0000-0000-0000000000b1", "mine.jpg", "Pending", "Pending", "Pending"));
        Gateway.Answers["/connector/requests/incoming"] = Page(Request("00000000-0000-0000-0000-0000000000b2", "theirs.jpg", "Pending", "Pending", "Pending", "for the paper"));

        var cut = Render<Requests>();

        cut.WaitForAssertion(() => cut.Markup.ShouldContain("mine.jpg"));
        cut.Markup.ShouldContain("theirs.jpg");
        cut.Markup.ShouldContain("for the paper");
        cut.Markup.ShouldContain("Waiting for the owner");
        cut.Markup.ShouldNotContain("Central approvals");
    }

    [Fact]
    public void The_owner_approves_with_the_days_and_a_note()
    {
        Gateway.Answers["/connector/status"] = ConnectorOn;
        Gateway.Answers["/central/status"] = Central.Replace("\"isConnector\":false", "\"isConnector\":false,\"isCentral\":false");
        Gateway.Answers["/connector/requests/mine"] = Page();
        Gateway.Answers["/connector/requests/incoming"] = Page(Request("00000000-0000-0000-0000-0000000000b2", "theirs.jpg", "Pending", "Pending", "Pending"));
        Gateway.Answers["/decision"] = Request("00000000-0000-0000-0000-0000000000b2", "theirs.jpg", "Pending", "Approved", "Pending");

        var cut = Render<Requests>();
        cut.WaitForAssertion(() => cut.Markup.ShouldContain("theirs.jpg"));
        cut.Find("input[type=number]").Change("10");
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Approve").Click();

        cut.WaitForAssertion(() => Gateway.Calls.ShouldContain(c => c.Method == HttpMethod.Post && c.Path.EndsWith("/decision") && c.Body!.Contains("\"approve\":true") && c.Body.Contains("\"days\":10")));
    }

    [Fact]
    public void The_central_unit_decides_what_waits_for_it()
    {
        Gateway.Answers["/connector/status"] = """{"mode":"Central","isConnector":false,"configured":false,"canDeposit":false}""";
        Gateway.Answers["/central/status"] = CentralOn;
        Gateway.Answers["/central/requests"] = Page(Request("00000000-0000-0000-0000-0000000000b3", "waiting.jpg", "Pending", "Approved", "Pending"));
        Gateway.Answers["/central-decision"] = Request("00000000-0000-0000-0000-0000000000b3", "waiting.jpg", "Approved", "Approved", "Approved");

        var cut = Render<Requests>();
        cut.WaitForAssertion(() => cut.Markup.ShouldContain("waiting.jpg"));
        cut.Markup.ShouldContain("Central approvals");
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Refuse").Click();

        cut.WaitForAssertion(() => Gateway.Calls.ShouldContain(c => c.Method == HttpMethod.Post && c.Path.EndsWith("/central-decision") && c.Body!.Contains("\"approve\":false")));
    }
}
