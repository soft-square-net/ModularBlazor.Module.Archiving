using System.Globalization;
using System.Text;

namespace soft.square.net.WebApi.Modules.Archiving.Core.RecordAggregate;

/// <summary>
/// Text normalized for search, the same way for what is stored and for what is asked: lower case; Arabic without
/// diacritics or tatweel, with the alef forms as ا, ى as ي, ة as ه, ؤ as و and ئ as ي; Arabic-Indic digits as 0-9; one
/// space between words. So "الأخبار" finds "الاخبار" and "٢٠٢٦" finds "2026".
/// </summary>
public static class SearchText
{
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var builder = new StringBuilder(text.Length);
        var space = false;
        foreach (var raw in text.Normalize(NormalizationForm.FormC))
        {
            var c = raw;
            if (c is >= 'ً' and <= 'ٟ' or 'ٰ' or 'ـ') continue; // harakat, superscript alef, tatweel
            c = c switch
            {
                'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
                'ى' => 'ي',
                'ة' => 'ه',
                'ؤ' => 'و',
                'ئ' => 'ي',
                >= '٠' and <= '٩' => (char)('0' + (c - '٠')),
                >= '۰' and <= '۹' => (char)('0' + (c - '۰')),
                _ => char.ToLowerInvariant(c)
            };
            if (char.IsWhiteSpace(c) || char.GetUnicodeCategory(c) is UnicodeCategory.DashPunctuation or UnicodeCategory.ConnectorPunctuation)
            {
                space = builder.Length > 0;
                continue;
            }
            if (space) builder.Append(' ');
            space = false;
            builder.Append(c);
        }
        return builder.ToString();
    }
}
