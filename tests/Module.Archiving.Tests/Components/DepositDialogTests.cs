using Bunit;
using soft.square.net.Module.Archiving.Dialogs;
using soft.square.net.ModularBlazor.Abstractions;

namespace soft.square.net.Module.Archiving.Tests.Components;

public class DepositDialogTests : ComponentTestBase
{
    private static readonly Guid File1 = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid File2 = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private IRenderedComponent<DepositDialog> Open(FakeDialog dialog) =>
        Render<DepositDialog>(p => p.AddCascadingValue<IDialogReference>(dialog));

    [Fact]
    public void Ids_come_from_ids_file_and_files_without_duplicates()
    {
        var p = new FakeDialog($$"""{"ids":["{{File1}}","not-an-id"],"file":{"id":"{{File2}}"},"files":[{"id":"{{File1}}"}]}""").GetParameters<DepositDialog.Parameters>();
        DepositDialog.IdsOf(p).ShouldBe([File1, File2]);
        DepositDialog.IdsOf(null).ShouldBeEmpty();
    }

    [Fact]
    public void A_tenant_that_is_not_a_connector_is_told_so_and_cannot_deposit()
    {
        Gateway.Answers["/connector/status"] = """{"mode":"Central","isConnector":false,"configured":false,"canDeposit":false}""";
        var cut = Open(new FakeDialog($$"""{"ids":["{{File1}}"]}"""));
        cut.WaitForAssertion(() => cut.Markup.ShouldContain("Connector mode"));
        cut.Find("button.mud-button-primary").HasAttribute("disabled").ShouldBeTrue();
    }

    [Fact]
    public void It_shows_what_the_archive_already_has_of_each_file()
    {
        Gateway.Answers["/connector/status"] = ConnectorOn;
        Gateway.Answers["/deposits/status"] = $$"""[{"fileId":"{{File1}}","version":1,"state":"Stored","lastError":null}]""";
        var cut = Open(new FakeDialog($$"""{"ids":["{{File1}}","{{File2}}"]}"""));
        cut.WaitForAssertion(() => cut.FindAll(".ar-files li").Count.ShouldBe(2));
        cut.Markup.ShouldContain("Stored");
    }

    [Fact]
    public void Depositing_posts_the_terms_and_closes_with_the_counts()
    {
        Gateway.Answers["/connector/status"] = ConnectorOn;
        Gateway.Answers["/deposits/status"] = "[]";
        Gateway.Answers["/connector/deposits"] = """{"outcomes":[],"sent":1,"waiting":0,"refused":0}""";
        var dialog = new FakeDialog($$"""{"ids":["{{File1}}"]}""");
        var cut = Open(dialog);
        cut.WaitForAssertion(() => cut.Find("button.mud-button-primary").HasAttribute("disabled").ShouldBeFalse());

        cut.Find("input[maxlength='64']").Change("cc-by");
        cut.Find("button.mud-button-primary").Click();

        cut.WaitForAssertion(() => dialog.Closed.ShouldNotBeNull());
        var post = Gateway.Calls.Single(c => c.Method == HttpMethod.Post && c.Path.EndsWith("/connector/deposits"));
        post.Body.ShouldNotBeNull().ShouldContain(File1.ToString());
        post.Body.ShouldContain("cc-by");
    }

    [Fact]
    public void Cancel_closes_without_a_result()
    {
        Gateway.Answers["/connector/status"] = ConnectorOn;
        Gateway.Answers["/deposits/status"] = "[]";
        var dialog = new FakeDialog($$"""{"ids":["{{File1}}"]}""");
        var cut = Open(dialog);
        cut.WaitForAssertion(() => cut.FindAll("button").Count.ShouldBe(2));
        cut.Find("button.mud-button-text").Click();
        dialog.Cancelled.ShouldBeTrue();
        dialog.Closed.ShouldBeNull();
    }
}
