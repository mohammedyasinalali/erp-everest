using System.Globalization;
using System.Text;

namespace Everest.Api.Imports;

/// <summary>
/// The old files have a nationality, not the passport's issuing country. For the company's markets they are the
/// same, so a known nationality (in Arabic, English or Turkish, as a country or a people, or a two-letter code)
/// gives the country. Anything else is set aside for a person to check rather than guessed.
/// </summary>
public static class Nationalities
{
    private static readonly (string Code, string[] Names)[] Table =
    [
        ("SY", ["سوريا", "سورية", "سوري", "سورية", "syria", "syrian", "suriye", "suriyeli"]),
        ("IQ", ["العراق", "عراق", "عراقي", "iraq", "iraqi", "irak", "iraklı", "irakli"]),
        ("IR", ["إيران", "ايران", "إيراني", "ايراني", "iran", "iranian", "persian", "iranlı", "iranli"]),
        ("JO", ["الأردن", "الاردن", "أردني", "اردني", "jordan", "jordanian", "ürdün", "urdun"]),
        ("LB", ["لبنان", "لبناني", "lebanon", "lebanese", "lübnan", "lubnan"]),
        ("PS", ["فلسطين", "فلسطيني", "palestine", "palestinian", "filistin", "filistinli"]),
        ("EG", ["مصر", "مصري", "egypt", "egyptian", "mısır", "misir"]),
        ("YE", ["اليمن", "يمن", "يمني", "yemen", "yemeni"]),
        ("SA", ["السعودية", "سعودي", "saudi arabia", "saudi", "suudi arabistan"]),
        ("KW", ["الكويت", "كويتي", "kuwait", "kuwaiti", "kuveyt"]),
        ("AE", ["الإمارات", "الامارات", "إماراتي", "اماراتي", "uae", "united arab emirates", "emirati", "birleşik arap emirlikleri"]),
        ("QA", ["قطر", "قطري", "qatar", "qatari", "katar"]),
        ("BH", ["البحرين", "بحريني", "bahrain", "bahraini"]),
        ("OM", ["عمان", "عُمان", "عماني", "oman", "omani", "umman"]),
        ("LY", ["ليبيا", "ليبي", "libya", "libyan", "libya"]),
        ("SD", ["السودان", "سوداني", "sudan", "sudanese"]),
        ("TN", ["تونس", "تونسي", "tunisia", "tunisian", "tunus"]),
        ("DZ", ["الجزائر", "جزائري", "algeria", "algerian", "cezayir"]),
        ("MA", ["المغرب", "مغربي", "morocco", "moroccan", "fas"]),
        ("SO", ["الصومال", "صومالي", "somalia", "somali"]),
        ("AF", ["أفغانستان", "افغانستان", "أفغاني", "افغاني", "afghanistan", "afghan", "afganistan"]),
        ("PK", ["باكستان", "باكستاني", "pakistan", "pakistani"]),
        ("AZ", ["أذربيجان", "اذربيجان", "أذربيجاني", "azerbaijan", "azerbaijani", "azerbaycan"]),
        ("TM", ["تركمانستان", "تركماني", "turkmenistan", "turkmen", "türkmenistan"]),
        ("UZ", ["أوزبكستان", "اوزبكستان", "uzbekistan", "uzbek", "özbekistan"]),
        ("KZ", ["كازاخستان", "kazakhstan", "kazakh", "kazakistan"]),
        ("TR", ["تركيا", "تركي", "turkey", "türkiye", "turkiye", "turkish", "türk"]),
        ("RU", ["روسيا", "روسي", "russia", "russian", "rusya"]),
        ("NG", ["نيجيريا", "nigeria", "nigerian", "nijerya"]),
    ];

    private static readonly Dictionary<string, string> ByName = Table
        .SelectMany(t => t.Names.Select(n => (Key: Key(n), t.Code)))
        .GroupBy(x => x.Key)
        .ToDictionary(g => g.Key, g => g.First().Code);

    private static readonly HashSet<string> Codes = Table.Select(t => t.Code).ToHashSet();

    /// <summary>The two-letter country for a nationality, or null when it isn't one we can tell.</summary>
    public static string? CountryOf(string? nationality)
    {
        if (string.IsNullOrWhiteSpace(nationality))
        {
            return null;
        }

        var trimmed = nationality.Trim();
        if (trimmed.Length == 2 && Codes.Contains(trimmed.ToUpperInvariant()))
        {
            return trimmed.ToUpperInvariant();
        }

        return ByName.GetValueOrDefault(Key(trimmed));
    }

    /// <summary>Letters only, no case or accents, Arabic tatweel and letter variants folded: "سوريّة" is "سوريه".</summary>
    private static string Key(string text)
    {
        var key = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (!char.IsLetter(c) || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            key.Append(c switch
            {
                'أ' or 'إ' or 'آ' => 'ا',
                'ة' => 'ه',
                'ى' => 'ي',
                'ı' => 'i',
                _ => char.ToLowerInvariant(c),
            });
        }

        return key.ToString();
    }
}
