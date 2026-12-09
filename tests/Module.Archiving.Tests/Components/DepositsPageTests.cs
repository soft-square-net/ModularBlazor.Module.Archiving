using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using soft.square.net.Module.Archiving.Pages;

namespace soft.square.net.Module.Archiving.Tests.Components;

public class DepositsPageTests : ComponentTestBase
{
    private const string Rules = """[{"id":"00000000-0000-0000-0000-000000000001","kind":"on-publish","enabled":true,"postKinds":[],"licences":[],"isDefault":true}]""";
    private const string Copies = """[{"id":"00000000-0000-0000-0000-0000000000c1","assetId":"00000000-0000-0000-0000-0000000000a1","fileName":"flagged.jpg","state":"Done","flagged":true,"flagReason":"rights withdrawn","createdBy":"u","createdAt":"2026-11-20T09:00:00+00:00"}]""";

    private void Seed()
    {
        Gateway.Answers["/connector/status"] = ConnectorOn;
        Gateway.Answers["/connector/rules"] = Rules;
        Gateway.Answers["/connector/deposits"] = """{"deposits":[{"id":"00000000-0000-0000-0000-0000000000d1","fileId":"f","version":2,"fileName":"queued.jpg","rule":"on-publish","state":"Pending","size":2048,"attempts":1,"lastError":"centre unreachable","requestedBy":"u","createdAt":"2026-11-20T09:00:00+00:00","updatedAt":"2026-11-20T09:00:00+00:00"}],"total":1,"page":1,"pageSize":50}""";
        Gateway.Answers["/connector/copies"] = Copies;
    }

    [Fact]
    public void It_lists_the_rules_the_waiting_deposits_and_the_flagged_copies()
    {
        Seed();
        var cut = Render<Deposits>();
        cut.WaitForAssertion(() => cut.Markup.ShouldContain("queued.jpg"));
        cut.Markup.ShouldContain("centre unreachable");
        cut.Markup.ShouldContain("On publish: pinned files");
        cut.Markup.ShouldContain("flagged.jpg");
        cut.Markup.ShouldContain("rights withdrawn");
        cut.Markup.ShouldContain("Background sending is off");
    }

    [Fact]
    public void A_refusal_the_server_coded_shows_in_the_users_language()
    {
        Seed();
        Gateway.Answers["/connector/deposits"] = Gateway.Answers["/connector/deposits"].Replace("centre unreachable", "No active agreement between this publication and the central archive allows this.")
            .Replace("\"requestedBy\"", "\"lastErrorCode\":\"central.no-agreement\",\"lastErrorArgs\":[],\"requestedBy\"");
        Services.AddSingleton<IStringLocalizerFactory>(new ArabicLocalizerFactory(new() { ["msg.central.no-agreement"] = "لا توجد اتفاقية فعّالة" }));

        var cut = Render<Deposits>();

        cut.WaitForAssertion(() => cut.Markup.ShouldContain("queued.jpg"));
        cut.Markup.ShouldContain("لا توجد اتفاقية فعّالة");
        cut.Markup.ShouldNotContain("No active agreement between");
    }

    [Fact]
    public void A_central_archive_says_it_is_not_a_connector()
    {
        Gateway.Answers["/connector/status"] = """{"mode":"Central","isConnector":false,"configured":false,"canDeposit":false}""";
        var cut = Render<Deposits>();
        cut.WaitForAssertion(() => cut.Markup.ShouldContain("Connector mode"));
        cut.Markup.ShouldNotContain("queued.jpg");
    }

    [Fact]
    public void Send_now_asks_the_archive_to_send_what_waits()
    {
        Seed();
        Gateway.Answers["/deposits/send"] = """{"outcomes":[],"sent":1,"waiting":0,"refused":0}""";
        var cut = Render<Deposits>();
        cut.WaitForAssertion(() => cut.Markup.ShouldContain("queued.jpg"));
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Send now").Click();
        cut.WaitForAssertion(() => Gateway.Calls.ShouldContain(c => c.Method == HttpMethod.Post && c.Path.EndsWith("/deposits/send")));
    }

    [Fact]
    public void Keeping_a_flagged_copy_dismisses_the_flag()
    {
        Seed();
        Gateway.Answers["/copies/00000000-0000-0000-0000-0000000000c1/dismiss"] = Copies.Replace("\"flagged\":true", "\"flagged\":false");
        var cut = Render<Deposits>();
        cut.WaitForAssertion(() => cut.Markup.ShouldContain("flagged.jpg"));
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Keep it").Click();
        cut.WaitForAssertion(() => Gateway.Calls.ShouldContain(c => c.Method == HttpMethod.Post && c.Path.EndsWith("/dismiss")));
    }

    [Fact]
    public void Rule_names_are_translatable_keys() => Deposits.RuleName("folder").ShouldBe("Files of a folder");
}
