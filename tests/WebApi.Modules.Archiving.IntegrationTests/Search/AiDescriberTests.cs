using System.Text.Json;
using soft.square.net.WebApi.Modules.Archiving.Infrastructure.Search;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Search;

namespace soft.square.net.WebApi.Modules.Archiving.IntegrationTests.Search;

/// <summary>Reading the Ai module's job result (the wire shape of Ai's <c>AiJobResult</c>).</summary>
public sealed class AiDescriberTests
{
    [Fact]
    public void A_media_patch_and_a_keywords_patch_become_texts_and_keyword_names()
    {
        using var json = JsonDocument.Parse("""
            { "servedBy": "local:qwen3", "note": null, "issues": [],
              "patches": [
                { "id": "1", "target": "media", "postId": 0, "baseVersion": 3,
                  "media": { "fileId": "6f0f1c2e-0000-0000-0000-000000000000", "culture": "ar",
                    "fields": [ { "field": "description", "language": "ar", "value": "وصف", "basis": "draft" },
                                { "field": "caption", "language": "en", "value": "A caption", "basis": "translation" } ] } },
                { "id": "2", "target": "keywords", "postId": 0, "baseVersion": 3,
                  "keywords": { "conceptIds": [], "matched": true, "candidates": [ { "label": "كرة القدم", "culture": "ar", "matches": [], "exact": false }, { "label": "Stadium", "culture": "en" } ] } }
              ] }
            """);

        var outcome = AiDescriber.Parse(json.RootElement);

        outcome.Status.ShouldBe(AiOutcome.Done);
        outcome.ServedBy.ShouldBe("local:qwen3");
        outcome.Texts.Select(t => (t.Field, t.Language, t.Basis)).ShouldBe([("description", "ar", "draft"), ("caption", "en", "translation")]);
        outcome.Keywords.Select(k => (k.Name, k.Language)).ShouldBe([("كرة القدم", "ar"), ("Stadium", "en")]);
    }

    [Fact]
    public void An_answer_with_nothing_says_why_with_the_first_issue()
    {
        using var json = JsonDocument.Parse("""{ "servedBy": "local", "note": null, "patches": [], "issues": [ { "code": "written", "message": "Every text is written." } ] }""");

        var outcome = AiDescriber.Parse(json.RootElement);

        outcome.Texts.ShouldBeEmpty();
        outcome.Message.ShouldBe("Every text is written.");
    }
}
