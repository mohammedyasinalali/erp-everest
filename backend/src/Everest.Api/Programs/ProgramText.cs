using System.Globalization;
using Everest.Domain.Common;
using Everest.Domain.Universities;

namespace Everest.Api.Programs;

/// <summary>Words for the fees PDF in Arabic, English and Turkish (the screens use the frontend's translations).</summary>
public static class ProgramText
{
    public static string Lang(string? lang) => lang is "ar" or "tr" ? lang : "en";

    private static readonly Dictionary<string, Dictionary<string, string>> Words = new()
    {
        ["en"] = new()
        {
            ["Associate"] = "Associate", ["Bachelor"] = "Bachelor", ["Master"] = "Master", ["PhD"] = "PhD",
            ["Turkish"] = "Turkish", ["English"] = "English", ["Arabic"] = "Arabic", ["German"] = "German",
            ["French"] = "French", ["Russian"] = "Russian", ["TurkishEnglish"] = "Turkish/English",
            ["Available"] = "Available", ["QuotaFull"] = "Quota full",
            ["in"] = "in", ["title"] = "University fees", ["date"] = "Date", ["phone"] = "Phone", ["email"] = "Email",
            ["university"] = "University", ["program"] = "Program", ["information"] = "Information",
            ["location"] = "Location", ["status"] = "Status", ["fees"] = "Fees", ["perYear"] = "per year",
            ["advance"] = "Advance payment", ["prep"] = "Prep school fees", ["deposit"] = "Deposit amount",
            ["feesNote"] = "Fees note", ["language"] = "Language", ["degree"] = "Degree", ["faculty"] = "Faculty",
            ["distance"] = "Distance", ["evening"] = "Evening", ["thesis"] = "Thesis", ["yes"] = "Yes", ["no"] = "No",
            ["filters"] = "Filters", ["all"] = "All programs", ["city"] = "City", ["country"] = "Country",
            ["major"] = "Major", ["price"] = "Price", ["search"] = "Search", ["page"] = "Page",
        },
        ["ar"] = new()
        {
            ["Associate"] = "دبلوم", ["Bachelor"] = "بكالوريوس", ["Master"] = "ماجستير", ["PhD"] = "دكتوراه",
            ["Turkish"] = "تركي", ["English"] = "إنكليزي", ["Arabic"] = "عربي", ["German"] = "ألماني",
            ["French"] = "فرنسي", ["Russian"] = "روسي", ["TurkishEnglish"] = "تركي/إنكليزي",
            ["Available"] = "متاح", ["QuotaFull"] = "المقاعد ممتلئة",
            ["in"] = "", ["title"] = "أقساط الجامعات", ["date"] = "التاريخ", ["phone"] = "الهاتف", ["email"] = "الإيميل",
            ["university"] = "الجامعة", ["program"] = "البرنامج", ["information"] = "معلومات",
            ["location"] = "المكان", ["status"] = "الحالة", ["fees"] = "القسط", ["perYear"] = "بالسنة",
            ["advance"] = "الدفع المسبق", ["prep"] = "السنة التحضيرية", ["deposit"] = "العربون",
            ["feesNote"] = "ملاحظة", ["language"] = "اللغة", ["degree"] = "الدرجة", ["faculty"] = "الكلية",
            ["distance"] = "عن بُعد", ["evening"] = "مسائي", ["thesis"] = "مع رسالة", ["yes"] = "نعم", ["no"] = "لا",
            ["filters"] = "الفلاتر", ["all"] = "كل البرامج", ["city"] = "المدينة", ["country"] = "البلد",
            ["major"] = "الاختصاص", ["price"] = "السعر", ["search"] = "بحث", ["page"] = "صفحة",
        },
        ["tr"] = new()
        {
            ["Associate"] = "Önlisans", ["Bachelor"] = "Lisans", ["Master"] = "Yüksek Lisans", ["PhD"] = "Doktora",
            ["Turkish"] = "Türkçe", ["English"] = "İngilizce", ["Arabic"] = "Arapça", ["German"] = "Almanca",
            ["French"] = "Fransızca", ["Russian"] = "Rusça", ["TurkishEnglish"] = "Türkçe/İngilizce",
            ["Available"] = "Uygun", ["QuotaFull"] = "Kontenjan dolu",
            ["in"] = "", ["title"] = "Üniversite ücretleri", ["date"] = "Tarih", ["phone"] = "Telefon", ["email"] = "E-posta",
            ["university"] = "Üniversite", ["program"] = "Program", ["information"] = "Bilgi",
            ["location"] = "Konum", ["status"] = "Durum", ["fees"] = "Ücret", ["perYear"] = "yıllık",
            ["advance"] = "Peşin ödeme", ["prep"] = "Hazırlık ücreti", ["deposit"] = "Depozito",
            ["feesNote"] = "Not", ["language"] = "Dil", ["degree"] = "Derece", ["faculty"] = "Fakülte",
            ["distance"] = "Uzaktan", ["evening"] = "İkinci öğretim", ["thesis"] = "Tezli", ["yes"] = "Evet", ["no"] = "Hayır",
            ["filters"] = "Filtreler", ["all"] = "Tüm programlar", ["city"] = "Şehir", ["country"] = "Ülke",
            ["major"] = "Bölüm", ["price"] = "Fiyat", ["search"] = "Arama", ["page"] = "Sayfa",
        },
    };

    public static string Word(string key, string lang) => Words[Lang(lang)][key];

    public static string DegreeName(Degree degree, string lang) => Word(degree.ToString(), lang);

    public static string LanguageName(StudyLanguage language, string lang) => Word(language.ToString(), lang);

    public static string StatusName(ProgramStatus status, string lang) => Word(status.ToString(), lang);

    public static string YesNo(bool value, string lang) => Word(value ? "yes" : "no", lang);

    /// <summary>"Bachelor in Computer Engineering (English)", "بكالوريوس Computer Engineering (إنكليزي)", "Computer Engineering Lisans (İngilizce)".</summary>
    public static string Title(Degree degree, string major, StudyLanguage language, string? languageNote, string lang)
    {
        var tongue = languageNote ?? LanguageName(language, lang);
        return Lang(lang) switch
        {
            "ar" => $"{DegreeName(degree, lang)} {major} ({tongue})",
            "tr" => $"{major} {DegreeName(degree, lang)} ({tongue})",
            _ => $"{DegreeName(degree, lang)} in {major} ({tongue})",
        };
    }

    /// <summary>"$6,500", "€9,500", "₺42,000"; null → "N/A".</summary>
    public static string Money(decimal? amount, Currency currency) => amount is { } a
        ? (currency switch { Currency.USD => "$", Currency.EUR => "€", _ => "₺" }) + a.ToString("#,0.##", CultureInfo.InvariantCulture)
        : "N/A";
}
