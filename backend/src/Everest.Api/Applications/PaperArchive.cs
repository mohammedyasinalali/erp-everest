using System.IO.Compression;
using Everest.Domain.Students;
using Everest.Infrastructure.Files;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Applications;

/// <summary>
/// Every paper on a student's file in one zip, for admissions to submit on a university's system: each named by the
/// student's code and what it is (EVR-00013_Passport.pdf), never by whatever the uploader called it.
/// </summary>
internal static class PaperArchive
{
    /// <summary>The papers' English names in the app, in plain letters with no spaces so no system mangles them.</summary>
    private static string Name(StudentFileKind kind) => kind switch
    {
        StudentFileKind.Passport => "Passport",
        StudentFileKind.NationalId => "ID_card",
        StudentFileKind.Photo => "Photo",
        StudentFileKind.Diploma => "High_school_diploma",
        StudentFileKind.Transcript => "Transcript",
        StudentFileKind.BachelorDiploma => "Bachelors_diploma",
        StudentFileKind.MasterDiploma => "Masters_diploma",
        StudentFileKind.RecommendationLetter => "Recommendation_letter",
        StudentFileKind.LanguageCertificate => "Language_certificate",
        StudentFileKind.Translation => "Translation",
        _ => "Other",
    };

    private static string Extension(string fileName, string contentType)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        if (extension is ".jpeg")
        {
            return ".jpg";
        }

        return extension.Length is > 1 and <= 6 && extension[1..].All(char.IsAsciiLetterOrDigit)
            ? extension
            : contentType switch
            {
                "application/pdf" => ".pdf",
                "image/jpeg" => ".jpg",
                "image/png" => ".png",
                "image/webp" => ".webp",
                "image/heic" => ".heic",
                _ => string.Empty,
            };
    }

    /// <summary>
    /// The zip, in a temporary file that goes away once it has been sent; null when the student has no papers.
    /// Two of a kind are numbered in the order they came: Passport, Passport_2.
    /// </summary>
    public static async Task<Stream?> BuildAsync(Student student, EverestDbContext db, IFileStorage storage, CancellationToken cancellationToken)
    {
        var papers = await db.StudentFiles.AsNoTracking()
            .Where(f => f.StudentId == student.Id)
            .OrderBy(f => f.Kind).ThenBy(f => f.CreatedAt).ThenBy(f => f.Id)
            .Select(f => new { f.Kind, f.File.FileName, f.File.ContentType, f.File.StorageKey })
            .ToListAsync(cancellationToken);
        if (papers.Count == 0)
        {
            return null;
        }

        var output = new FileStream(
            Path.GetTempFileName(), FileMode.Create, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);
        try
        {
            using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var kind in papers.GroupBy(p => p.Kind))
                {
                    var number = 0;
                    foreach (var paper in kind)
                    {
                        number++;
                        await using var content = await storage.OpenReadAsync(paper.StorageKey, cancellationToken);
                        if (content is null)
                        {
                            continue;
                        }

                        var suffix = number == 1 ? string.Empty : $"_{number}";
                        // Scans and photos are compressed already: squeezing them again only costs time.
                        var entry = zip.CreateEntry(
                            $"{student.Code}_{Name(kind.Key)}{suffix}{Extension(paper.FileName, paper.ContentType)}", CompressionLevel.Fastest);
                        await using var target = entry.Open();
                        await content.CopyToAsync(target, cancellationToken);
                    }
                }
            }

            output.Position = 0;
            return output;
        }
        catch
        {
            await output.DisposeAsync();
            throw;
        }
    }
}
