using Everest.Domain.Common;

namespace Everest.Domain.Files;

/// <summary>
/// Metadata for an uploaded file (receipt image, contract PDF…). The bytes live in file storage
/// under <see cref="StorageKey"/>; only the metadata is in the database.
/// </summary>
public class StoredFile : Entity
{
    public const long MaxSizeBytes = 10 * 1024 * 1024;

    public string FileName { get; private set; } = null!;

    public string ContentType { get; private set; } = null!;

    public long SizeBytes { get; private set; }

    public string StorageKey { get; private set; } = null!;

    private StoredFile()
    {
    }

    public StoredFile(string fileName, string contentType, long sizeBytes, string storageKey)
    {
        if (sizeBytes <= 0 || sizeBytes > MaxSizeBytes)
        {
            throw new DomainException("File must be between 1 byte and 10 MB.");
        }

        FileName = Guard.Required(fileName, nameof(FileName));
        ContentType = Guard.Required(contentType, nameof(ContentType));
        SizeBytes = sizeBytes;
        StorageKey = Guard.Required(storageKey, nameof(StorageKey));
    }
}
