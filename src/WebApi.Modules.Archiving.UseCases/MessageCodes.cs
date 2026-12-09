using System.Text.RegularExpressions;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Requests;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Retention;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Search;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases;

/// <summary>
/// The refusals the server words in English, as stable codes the screens translate: the English text stays in the response (for logs,
/// scripts and a screen without the translation), the code and its arguments ride beside it (<c>code</c> and <c>args</c> on a problem
/// response, <c>...ErrorCode</c> on the records that keep a message, like a deposit's note). The Arabic texts are the module's
/// <c>i18n/ar.json</c> keys <c>msg.{code}</c>, with <c>{0}</c>, <c>{1}</c> for the arguments.
/// </summary>
public static class MessageCodes
{
    /// <summary>A code and the numbers or names its text carries.</summary>
    public sealed record Coded(string Code, IReadOnlyList<string> Args);

    private static readonly (string Code, string Text)[] Fixed =
    [
        ("connector.not-connector", ConnectorMessages.NotConnector),
        ("connector.not-configured", ConnectorMessages.NotConfigured),
        ("connector.denied", ConnectorMessages.Denied),
        ("connector.no-such-file", ConnectorMessages.NoSuchFile),
        ("connector.not-a-file", ConnectorMessages.NotAFile),
        ("connector.not-ready", ConnectorMessages.NotReady),
        ("central.not-central", CentralMessages.NotCentral),
        ("central.denied", CentralMessages.Denied),
        ("central.no-agreement", CentralMessages.NoAgreement),
        ("central.agreements-unreadable", CentralMessages.AgreementsUnreadable),
        ("central.no-such-asset", CentralMessages.NoSuchAsset),
        ("central.no-such-collection", CentralMessages.NoSuchCollection),
        ("central.deposit-from-publication", "Files are deposited by publications, from their own tenant."),
        ("central.needs-ticket", "A deposit needs the export ticket of the file."),
        ("request.no-such-request", RequestMessages.NoSuchRequest),
        ("request.needs-reason", RequestMessages.NeedsReason),
        ("request.own-file", RequestMessages.OwnFile),
        ("request.already-open", RequestMessages.AlreadyOpen),
        ("request.not-yours", RequestMessages.NotYours),
        ("retention.no-such-hold", RetentionMessages.NoSuchHold),
        ("retention.no-such-purge", RetentionMessages.NoSuchPurge),
        ("retention.held", RetentionMessages.Held),
        ("retention.not-purgeable", RetentionMessages.NotPurgeable),
        ("retention.purge-open", RetentionMessages.AlreadyOpen),
        ("retention.no-collection", RetentionMessages.NoCollection),
        ("retention.closed", RetentionMessages.Closed),
        ("search.no-index", SearchMessages.NoIndex),
        ("search.index-down", SearchMessages.IndexDown),
        ("storage.not-set", "Archiving:ApiBaseUrl is not set: the archive cannot reach Storage."),
        ("storage.unreachable", "Storage could not be reached; try again shortly."),
        ("deposit.import-never-started", "The import never started."),
        ("deposit.import-mismatch", "The file Storage copied does not match the deposit's size and SHA-256."),
        ("deposit.no-file", "The deposit does not name a file."),
    ];

    private static readonly (string Code, Regex Pattern)[] Patterns =
    [
        ("deposit.quota-used", new(@"The collection's quota is used up: (\d+) bytes left, the file is (\d+)\.", RegexOptions.Compiled)),
        ("deposit.no-version", new(@"'([^']*)' has no version (\d+)\.", RegexOptions.Compiled)),
        ("storage.refused", new(@"Storage refused to ([^(]*) \((\d{3})\)\.", RegexOptions.Compiled)),
    ];

    /// <summary>
    /// The refusals a user meets in the Files explorer's place, in Arabic: the explorer shows the response text as it is (no client module of
    /// this module is there to translate a code), so these are worded here. The rest of the module's screens translate by code (<c>i18n/ar.json</c>).
    /// </summary>
    private static readonly Dictionary<string, string> PlaceArabic = new()
    {
        ["connector.denied"] = "ليست لديك صلاحية لهذا في موصل أرشيف المطبوعة.",
        ["connector.not-configured"] = "لا يوجد أرشيف مركزي لهذه المطبوعة.",
        ["central.denied"] = "ليست لديك صلاحية لهذا في الأرشيف المركزي.",
        ["central.no-agreement"] = "لا توجد اتفاقية فعّالة بين هذه المطبوعة والأرشيف المركزي تسمح بذلك.",
        ["central.agreements-unreadable"] = "تعذّرت قراءة الاتفاقيات من المؤسسة؛ حاول بعد قليل.",
        ["central.no-such-asset"] = "لا يوجد هذا الملف في الأرشيف المركزي.",
        ["request.needs-reason"] = "اذكر سبب الحاجة إلى الأصل (٣ أحرف على الأقل).",
        ["request.own-file"] = "هذه المطبوعة تملك الملف: لا تحتاج إلى طلب.",
        ["request.already-open"] = "الأصل مفتوح بالفعل لهذه المطبوعة.",
        ["storage.unreachable"] = "تعذّر الوصول إلى التخزين؛ حاول بعد قليل.",
        ["storage.not-set"] = "لم يُضبط Archiving:ApiBaseUrl: لا يستطيع الأرشيف الوصول إلى التخزين.",
    };

    /// <summary>A refusal's text in the explorer's language: Arabic for a message in <see cref="PlaceArabic"/>, else as it is.</summary>
    public static string? Localize(string? detail, string language) =>
        language.StartsWith("ar", StringComparison.OrdinalIgnoreCase) && Of(detail) is { } coded && PlaceArabic.TryGetValue(coded.Code, out var ar) ? ar : detail;

    /// <summary>Every code the module can answer with (each has its <c>msg.{code}</c> text in the client's ar.json).</summary>
    public static IEnumerable<string> All => Fixed.Select(f => f.Code).Concat(Patterns.Select(p => p.Code));

    /// <summary>The code for a message (the first known text found in it, so a joined list of messages gets its first), or null.</summary>
    public static Coded? Of(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return null;
        Coded? best = null;
        var at = int.MaxValue;
        foreach (var (code, text) in Fixed)
        {
            var i = message.IndexOf(text, StringComparison.Ordinal);
            if (i >= 0 && i < at) { best = new(code, []); at = i; }
        }
        foreach (var (code, pattern) in Patterns)
        {
            var m = pattern.Match(message);
            if (m.Success && m.Index < at) { best = new(code, [.. m.Groups.Cast<Group>().Skip(1).Select(g => g.Value.Trim())]); at = m.Index; }
        }
        return best;
    }
}
