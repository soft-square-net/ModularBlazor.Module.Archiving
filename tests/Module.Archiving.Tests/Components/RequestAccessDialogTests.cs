using System.Reflection;
using System.Text.Json;
using Bunit;
using soft.square.net.Module.Archiving.Dialogs;
using soft.square.net.ModularBlazor.Abstractions;

namespace soft.square.net.Module.Archiving.Tests.Components;

/// <summary>"Request access…" of the Central archive place asks why the original is needed; the place's command sends the request.</summary>
public class RequestAccessDialogTests : ComponentTestBase
{
    private IRenderedComponent<RequestAccessDialog> Open(FakeDialog dialog) =>
        Render<RequestAccessDialog>(p => p.AddCascadingValue<IDialogReference>(dialog));

    [Fact]
    public void It_shows_the_file_and_cannot_be_sent_without_a_reason()
    {
        var cut = Open(new FakeDialog("""{"name":"cairo.jpg","count":3}"""));

        cut.Markup.ShouldContain("cairo.jpg");
        cut.Markup.ShouldContain("and 2 more");
        cut.Find("button.mud-button-primary").HasAttribute("disabled").ShouldBeTrue();
    }

    [Fact]
    public void It_closes_with_the_reason_and_the_days()
    {
        var dialog = new FakeDialog("""{"name":"cairo.jpg","count":1}""");
        var cut = Open(dialog);

        cut.Find("textarea").Input("  for the front page ");
        cut.Find("input[type=number]").Change("7");
        cut.Find("button.mud-button-primary").Click();

        var closed = JsonSerializer.SerializeToElement(dialog.Closed);
        closed.GetProperty("reason").GetString().ShouldBe("for the front page");
        closed.GetProperty("days").GetInt32().ShouldBe(7);
    }

    [Fact]
    public void Cancel_closes_nothing()
    {
        var dialog = new FakeDialog(null);
        var cut = Open(dialog);

        cut.FindAll("button").First(b => b.TextContent.Trim() == "Cancel").Click();

        dialog.Cancelled.ShouldBeTrue();
        dialog.Closed.ShouldBeNull();
    }

    [Fact]
    public void The_dialog_provides_the_explorers_place_to_storage()
    {
        // Storage's explorer reads this from the module's metadata: "storage:place" on a dialog of the module.
        var attribute = typeof(RequestAccessDialog).GetCustomAttribute<ClientDialogAttribute>()!;

        attribute.Id.ShouldBe(ArchivingDialogs.RequestAccess);
        attribute.Provides.ShouldContain("storage:place");
        attribute.Permissions.ShouldContain("archiving.browse");
    }

    [Fact]
    public void The_new_texts_are_in_arabic()
    {
        var ar = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "../../../../../src/Module.Archiving/i18n/ar.json"))).RootElement;
        foreach (var key in new[] { "Request access", "Why is the original needed?", "Days of access (optional)", "and {0} more" })
            ar.TryGetProperty(key, out var text).ShouldBeTrue(key);
    }
}
