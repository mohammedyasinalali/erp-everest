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

    public const long MaxLogoBytes = 1024 * 1024;

    /// <summary>
    /// A logo: PNG, JPEG or WebP up to 1 MB, checked by its first bytes too (a renamed PDF or an
    /// SVG, which can carry scripts, is refused). Returns the file metadata, not yet saved to the database.
    /// </summary>
    public static async Task<Result> SaveImageAsync(IFormFile? upload, string folder, IFileStorage storage)
    {
        if (upload is null || upload.Length == 0)
        {
            return new(null, "A file is required.");
        }

        if (upload.Length > MaxLogoBytes)
        {
            return new(null, "The logo must be 1 MB or smaller.");
        }

        var header = new byte[12];
        await using (var peek = upload.OpenReadStream())
        {
            await peek.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false);
        }

        var extension = upload.ContentType switch
        {
            "image/png" when header.AsSpan().StartsWith((byte[])[0x89, 0x50, 0x4E, 0x47]) => ".png",
            "image/jpeg" when header.AsSpan().StartsWith((byte[])[0xFF, 0xD8, 0xFF]) => ".jpg",
            "image/webp" when header.AsSpan(0, 4).SequenceEqual("RIFF"u8) && header.AsSpan(8, 4).SequenceEqual("WEBP"u8) => ".webp",
            _ => null,
        };
        if (extension is null)
        {
            return new(null, "The logo must be a PNG, JPG or WebP image.");
        }

        var key = $"{folder}/{Guid.CreateVersion7():N}{extension}";
        await using (var stream = upload.OpenReadStream())
        {
            await storage.SaveAsync(key, stream);
        }

        return new(new StoredFile("logo" + extension, upload.ContentType, upload.Length, key), null);
    }

    /// <summary>
    /// Validates and stores an upload. Returns the file metadata (not yet saved to the database).
    /// The first bytes must match the declared type, so a renamed file can't be served as a PDF or image.
    /// </summary>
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

        var header = new byte[FileSignature.HeaderLength];
        await using (var peek = upload.OpenReadStream())
        {
            var read = await peek.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false);
            if (!FileSignature.Matches(upload.ContentType, header.AsSpan(0, read)))
            {
                return new(null, "The file's content doesn't match its type.");
            }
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
