using Everest.Domain.Files;
using Everest.Infrastructure.Files;

namespace Everest.Api.Files;

internal static class FileUploads
{
    /// <summary>PDF and common photo formats: what agents photograph or scan receipts and papers as.</summary>
    private static readonly Dictionary<string, string> AllowedTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["application/pdf"] = ".pdf",
        ["image/jpeg"] = ".jpg",
        ["image/png"] = ".png",
        ["image/webp"] = ".webp",
        ["image/heic"] = ".heic",
    };

    public record Result(StoredFile? File, string? Error);

    /// <summary>Validates and stores an upload. Returns the file metadata (not yet saved to the database).</summary>
    public static async Task<Result> SaveAsync(IFormFile? upload, string folder, IFileStorage storage)
    {
        if (upload is null || upload.Length == 0)
        {
            return new(null, "A file is required.");
        }

        if (upload.Length > StoredFile.MaxSizeBytes)
        {
            return new(null, "File must be 10 MB or smaller.");
        }

        if (!AllowedTypes.TryGetValue(upload.ContentType, out var extension))
        {
            return new(null, "Only PDF or image files (JPG, PNG, WEBP, HEIC) are allowed.");
        }

        var now = DateTime.UtcNow;
        var key = $"{folder}/{now:yyyy}/{now:MM}/{Guid.CreateVersion7():N}{extension}";
        var fileName = Path.GetFileName(upload.FileName);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            fileName = "file" + extension;
        }

        await using (var stream = upload.OpenReadStream())
        {
            await storage.SaveAsync(key, stream);
        }

        return new(new StoredFile(fileName[..Math.Min(fileName.Length, 255)], upload.ContentType, upload.Length, key), null);
    }
}
