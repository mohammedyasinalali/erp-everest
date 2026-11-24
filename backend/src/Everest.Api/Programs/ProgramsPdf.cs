using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using static Everest.Api.Programs.ProgramText;

namespace Everest.Api.Programs;

/// <summary>Who the PDF comes from: the agent who downloads it, or the company.</summary>
public record PdfBranding(byte[] Logo, string Name, string? Email, string? Phone);

/// <summary>The fees catalog as a PDF, laid out like the company's existing programs sheet.</summary>
public static class ProgramsPdf
{
    public const int MaxRows = 1000;
    private const string Font = "IBM Plex Sans Arabic";
    private static readonly string Navy = "#203252";
    private static readonly string Muted = "#6b7280";
    private static readonly string Line = "#e5e7eb";

    private static readonly Lazy<bool> Setup = new(() =>
    {
        QuestPDF.Settings.License = LicenseType.Community;
        // A missing glyph (e.g. an unusual currency sign) shouldn't fail the whole download.
        QuestPDF.Settings.ThrowOnMissingTextGlyphs = false;
        var fonts = Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts");
        foreach (var file in Directory.GetFiles(fonts, "*.ttf"))
        {
            QuestPDF.Drawing.FontManager.RegisterFontFromFile(file);
        }

        return true;
    });

    public static byte[] EverestLogo { get; } =
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "everest-logo.png"));

    public static byte[] Render(
        IReadOnlyList<ProgramRow> rows,
        IReadOnlyDictionary<Guid, byte[]> universityLogos,
        PdfBranding branding,
        string filterSummary,
        DateOnly today,
        string lang)
    {
        _ = Setup.Value;
        lang = Lang(lang);
        var rtl = lang == "ar";

        // Amounts, phone numbers and Latin notes inside Arabic lines are isolated left-to-right,
        // so "$6,500" doesn't come out as "6,500$".
        // Left-to-right marks on both sides: everything between them (spaces and digits too) reads LTR.
        string Ltr(string text) => rtl ? $"\u200E{text}\u200E" : text;
        string Cash(decimal? amount, Domain.Common.Currency currency) => Ltr(Money(amount, currency));

        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(24);
            page.DefaultTextStyle(t => t.FontFamily(Font).FontSize(8.5f).FontColor("#111827"));
            if (rtl)
            {
                page.ContentFromRightToLeft();
            }

            // Contact details sit at the far end from the logo, whichever way the page reads.
            IContainer End(IContainer c) => rtl ? c.AlignLeft() : c.AlignRight();
            page.Header().PaddingBottom(10).Column(col =>
            {
                col.Item().Row(row =>
                {
                    row.Spacing(16);
                    row.ConstantItem(150).Height(56).AlignMiddle().Element(e => Logo(e, branding.Logo));
                    row.RelativeItem().AlignMiddle().Column(c =>
                    {
                        End(c.Item()).Text(branding.Name).SemiBold().FontSize(11).FontColor(Navy);
                        if (branding.Email is { } email)
                        {
                            End(c.Item()).Text($"{Word("email", lang)}: {Ltr(email)}");
                        }

                        if (branding.Phone is { } phone)
                        {
                            End(c.Item()).Text($"{Word("phone", lang)}: {Ltr(phone)}");
                        }

                        End(c.Item()).Text($"{Word("date", lang)}: {Ltr(today.ToString("dd/MM/yyyy"))}");
                    });
                });
                col.Item().PaddingTop(10).Text(Word("title", lang)).SemiBold().FontSize(15).FontColor(Navy);
                col.Item().Text(filterSummary).FontColor(Muted);
            });

            page.Content().Table(table =>
            {
                table.ColumnsDefinition(c =>
                {
                    c.ConstantColumn(22);
                    c.ConstantColumn(48);
                    c.RelativeColumn(1.4f);
                    c.RelativeColumn(3.2f);
                    c.RelativeColumn(2);
                    c.RelativeColumn(1.3f);
                    c.RelativeColumn(1.3f);
                });

                table.Header(h =>
                {
                    foreach (var title in new[] { "#", "", Word("university", lang), Word("program", lang), Word("information", lang), Word("location", lang), Word("status", lang) })
                    {
                        h.Cell().Background("#f3f4f6").Padding(5).Text(title).SemiBold().FontColor(Navy);
                    }
                });

                var n = 0;
                foreach (var p in rows)
                {
                    n++;
                    IContainer Cell() => table.Cell().BorderBottom(0.5f).BorderColor(Line).Padding(5);
                    Cell().Text(n.ToString()).FontColor(Muted);
                    Cell().Height(44).AlignMiddle().Element(e =>
                    {
                        if (universityLogos.TryGetValue(p.UniversityId, out var logo))
                        {
                            Logo(e, logo);
                        }
                    });
                    Cell().Text(p.University);
                    Cell().Column(c =>
                    {
                        c.Item().Text(Title(p.Degree, Ltr(p.Name), p.Language, p.LanguageNote is { } ln ? Ltr(ln) : null, lang)).SemiBold();
                        Fee(c, $"{Word("fees", lang)}: ", $"{Cash(p.AnnualFee, p.Currency)} {Word("perYear", lang)}");
                        Fee(c, $"{Word("advance", lang)}: ", Cash(p.AdvancePayment, p.Currency));
                        Fee(c, $"{Word("prep", lang)}: ", Cash(p.PrepSchool, p.Currency));
                        Fee(c, $"{Word("deposit", lang)}: ", Cash(p.Deposit, p.Currency));
                        if (p.FeesNote is { } note)
                        {
                            Fee(c, $"{Word("feesNote", lang)}: ", note);
                        }
                    });
                    Cell().Column(c =>
                    {
                        Fee(c, $"{Word("language", lang)}: ", p.LanguageNote is { } note ? Ltr(note) : LanguageName(p.Language, lang));
                        Fee(c, $"{Word("degree", lang)}: ", DegreeName(p.Degree, lang));
                        if (p.Faculty is { } faculty)
                        {
                            Fee(c, $"{Word("faculty", lang)}: ", faculty);
                        }
                    });
                    Cell().Text(string.Join(", ", new[] { p.Country, p.City }.Where(s => !string.IsNullOrEmpty(s))));
                    Cell().Column(c =>
                    {
                        var full = p.Status == Domain.Universities.ProgramStatus.QuotaFull;
                        c.Item().Text(StatusName(p.Status, lang)).SemiBold().FontColor(full ? "#b91c1c" : "#15803d");
                        c.Item().Text($"{Word("distance", lang)}: {YesNo(p.Distance, lang)}").FontColor(Muted);
                        c.Item().Text($"{Word("evening", lang)}: {YesNo(p.Evening, lang)}").FontColor(Muted);
                        if (p.Thesis is { } thesis)
                        {
                            c.Item().Text($"{Word("thesis", lang)}: {YesNo(thesis, lang)}").FontColor(Muted);
                        }
                    });
                }
            });

            page.Footer().AlignCenter().Text(t =>
            {
                t.DefaultTextStyle(s => s.FontColor(Muted));
                t.Span($"{Word("page", lang)} ");
                t.CurrentPageNumber();
                t.Span(" / ");
                t.TotalPages();
            });
        })).GeneratePdf();
    }

    private static void Fee(ColumnDescriptor column, string label, string value) =>
        column.Item().Text(t =>
        {
            t.Span(label).FontColor(Muted);
            t.Span(value);
        });

    /// <summary>Draws a logo; an image QuestPDF can't decode is left out rather than failing the PDF.</summary>
    private static void Logo(IContainer container, byte[] bytes)
    {
        Image image;
        try
        {
            image = Image.FromBinaryData(bytes);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return;
        }

        container.Image(image).FitArea();
    }
}
