namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Explorer;

/// <summary>The place's words in the user's language (Arabic is the platform's default; English otherwise). Keys are the English texts.</summary>
public static class PlaceTexts
{
    private static readonly Dictionary<string, string> Arabic = new()
    {
        ["Central archive"] = "الأرشيف المركزي",
        ["Request access…"] = "طلب الوصول…",
        ["Use in a post…"] = "استخدام في مقال…",
        ["Publication"] = "الجهة المالكة",
        ["Title"] = "العنوان",
        ["Licence"] = "الترخيص",
        ["Visibility"] = "الظهور",
        ["Originals open"] = "الأصل متاح",
        ["Deposited"] = "تاريخ الإيداع",
        ["Files"] = "الملفات",
        ["Language"] = "اللغة",
        ["Yes"] = "نعم",
        ["No"] = "لا",
        ["Choose a folder"] = "اختر مجلداً",
        ["Request access"] = "طلب الوصول",
        ["Copied \"{0}\" to your files."] = "نُسخ «{0}» إلى ملفاتك.",
        ["Requested \"{0}\": the owner decides first."] = "طُلب «{0}»: يقرر المالك أولاً.",
        ["The request for \"{0}\" is {1}."] = "حالة طلب «{0}»: {1}.",
        ["Choose the folder the file is copied into."] = "اختر المجلد الذي سيُنسخ إليه الملف.",
        ["Unknown command."] = "أمر غير معروف.",
        ["owner"] = "المالك فقط",
        ["publications"] = "جهات محددة",
        ["organization"] = "كل الجهات المتفق معها",
    };

    public static string Get(string language, string english, params object[] args)
    {
        var text = language.StartsWith("ar", StringComparison.OrdinalIgnoreCase) && Arabic.TryGetValue(english, out var ar) ? ar : english;
        return args.Length == 0 ? text : string.Format(text, args);
    }

    /// <summary>The first language of an Accept-Language header ("ar-EG,ar;q=0.9" → "ar"); Arabic when there is none.</summary>
    public static string LanguageOf(string? acceptLanguage)
    {
        var first = acceptLanguage?.Split(',', 2)[0].Split(';', 2)[0].Trim();
        return string.IsNullOrEmpty(first) || first == "*" ? "ar" : first.Split('-', 2)[0].ToLowerInvariant();
    }
}
