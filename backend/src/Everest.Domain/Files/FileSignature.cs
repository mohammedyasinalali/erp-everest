namespace Everest.Domain.Files;

/// <summary>Checks a file's first bytes against its declared type, so a renamed file is refused.</summary>
public static class FileSignature
{
    public const int HeaderLength = 12;

    public static bool Matches(string contentType, ReadOnlySpan<byte> header) => contentType.ToLowerInvariant() switch
    {
        "application/pdf" => header.StartsWith("%PDF"u8),
        "image/jpeg" => header.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]),
        "image/png" => header.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]),
        "image/webp" => header.Length >= 12 && header.StartsWith("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8),
        "image/heic" => header.Length >= 12 && header[4..8].SequenceEqual("ftyp"u8) && IsHeicBrand(header[8..12]),
        _ => false,
    };

    private static bool IsHeicBrand(ReadOnlySpan<byte> brand) =>
        brand.SequenceEqual("heic"u8) || brand.SequenceEqual("heix"u8)
        || brand.SequenceEqual("mif1"u8) || brand.SequenceEqual("msf1"u8);
}
