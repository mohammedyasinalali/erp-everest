using Everest.Api.Programs;

namespace Everest.Api.Exports;

/// <summary>Words for the exported tables in English, Arabic and Turkish (the screens use the frontend's translations).</summary>
internal static class ExportText
{
    private static readonly Dictionary<string, (string En, string Ar, string Tr)> Words = new()
    {
        ["students"] = ("Students", "الطلاب", "Öğrenciler"),
        ["agents"] = ("Agents", "الوكلاء", "Acenteler"),
        ["applications"] = ("Applications", "الطلبات", "Başvurular"),
        ["by"] = ("Exported by", "صدّره", "Dışa aktaran"),
        ["at"] = ("Exported at", "وقت التصدير", "Dışa aktarma zamanı"),
        ["istanbul"] = ("Istanbul time", "توقيت إسطنبول", "İstanbul saati"),
        ["filter"] = ("Filter", "الفلتر", "Filtre"),
        ["search"] = ("a search", "بحث", "arama"),
        ["rows"] = ("Rows", "عدد الأسطر", "Satır sayısı"),
        ["code"] = ("Code", "الكود", "Kod"),
        ["student"] = ("Student", "الطالب", "Öğrenci"),
        ["studentCode"] = ("Student code", "كود الطالب", "Öğrenci kodu"),
        ["nationality"] = ("Nationality", "الجنسية", "Uyruk"),
        ["universities"] = ("Universities", "الجامعات", "Üniversiteler"),
        ["agent"] = ("Agent", "الوكيل", "Acente"),
        ["installments"] = ("Installments", "الأقساط", "Taksitler"),
        ["missingReceipts"] = ("Missing receipts", "ديكونتات ناقصة", "Eksik dekontlar"),
        ["pendingReview"] = ("Receipts to review", "ديكونتات للمراجعة", "İncelenecek dekontlar"),
        ["nextDue"] = ("Next due", "أقرب استحقاق", "Sonraki vade"),
        ["missingPapers"] = ("Missing papers", "أوراق ناقصة", "Eksik belgeler"),
        ["country"] = ("Country", "البلد", "Ülke"),
        ["city"] = ("City", "المدينة", "Şehir"),
        ["market"] = ("Market", "السوق", "Pazar"),
        ["owner"] = ("Responsible", "المسؤول", "Sorumlu"),
        ["status"] = ("Status", "الحالة", "Durum"),
        ["university"] = ("University", "الجامعة", "Üniversite"),
        ["program"] = ("Program", "البرنامج", "Program"),
        ["degree"] = ("Degree", "الدرجة", "Derece"),
        ["language"] = ("Language", "اللغة", "Dil"),
        ["intake"] = ("Intake", "الدفعة", "Dönem"),
        ["stage"] = ("Stage", "المرحلة", "Aşama"),
        ["since"] = ("In it since", "بالمرحلة من", "Aşama tarihi"),
        ["All"] = ("All", "الكل", "Tümü"),
        ["MissingReceipts"] = ("Missing receipts", "ديكونتات ناقصة", "Eksik dekont"),
        ["PendingReview"] = ("To review", "للمراجعة", "İncelenecek"),
        ["Direct"] = ("Came directly", "إجوا مباشرة", "Doğrudan gelen"),
        ["Active"] = ("Active", "نشط", "Aktif"),
        ["Suspended"] = ("Suspended", "موقوف", "Askıda"),
        ["Submitted"] = ("Submitted", "تم التقديم", "Gönderildi"),
        ["MissingPapers"] = ("Missing papers", "نقص أوراق", "Eksik evrak"),
        ["PreliminaryAcceptance"] = ("Preliminary acceptance", "قبول مبدئي", "Ön kabul"),
        ["PaymentUnderReview"] = ("Payment under review", "دفع قيد المراجعة", "Ödeme inceleniyor"),
        ["FinalAcceptance"] = ("Final acceptance", "قبول نهائي", "Kesin kabul"),
        ["Completed"] = ("Completed", "مكتمل", "Tamamlandı"),
        ["Rejected"] = ("Rejected", "مرفوض", "Reddedildi"),
        ["Cancelled"] = ("Cancelled", "ملغى", "İptal edildi"),
        ["Fall"] = ("Fall", "الخريف", "Güz"),
        ["Spring"] = ("Spring", "الربيع", "Bahar"),
        ["Summer"] = ("Summer", "الصيف", "Yaz"),
        ["Open"] = ("Open", "المفتوحة", "Açık"),
    };

    public static string Lang(string? lang) => ProgramText.Lang(lang);

    /// <summary>A title, or a value's name; degrees and study languages read as in the fees PDF.</summary>
    public static string Word(string key, string? lang) =>
        Words.TryGetValue(key, out var word)
            ? Lang(lang) switch { "ar" => word.Ar, "tr" => word.Tr, _ => word.En }
            : ProgramText.Word(key, Lang(lang));
}
