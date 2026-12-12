using Everest.Domain.Files;

namespace Everest.Domain.Tests;

public class FileSignatureTests
{
    public static TheoryData<string, byte[], bool> Contents => new()
    {
        { "application/pdf", "%PDF-1.7 rest"u8.ToArray(), true },
        { "application/pdf", "hello, not a pdf"u8.ToArray(), false },
        { "application/pdf", [0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0, 0, 0, 0, 0], false },
        { "application/pdf", "%P"u8.ToArray(), false },
        { "image/jpeg", [0xFF, 0xD8, 0xFF, 0xE0], true },
        { "image/png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A], true },
        { "image/webp", "RIFF1234WEBP"u8.ToArray(), true },
        { "image/webp", "RIFF1234WAVE"u8.ToArray(), false },
        { "image/webp", "RIFF"u8.ToArray(), false },
        { "image/heic", [0, 0, 0, 0x18, .. "ftypheic"u8], true },
        { "image/heic", [0, 0, 0, 0x18, .. "ftypheix"u8], true },
        { "image/heic", [0, 0, 0, 0x18, .. "ftypmif1"u8], true },
        { "image/heic", [0, 0, 0, 0x18, .. "ftypmsf1"u8], true },
        { "image/heic", [0, 0, 0, 0x18, .. "ftypmp42"u8], false },
        { "text/html", "<html>"u8.ToArray(), false },
    };

    [Theory]
    [MemberData(nameof(Contents))]
    public void First_bytes_must_match_the_declared_type(string type, byte[] bytes, bool expected) =>
        Assert.Equal(expected, FileSignature.Matches(type, bytes));

    [Fact]
    public void Declared_type_is_not_case_sensitive() =>
        Assert.True(FileSignature.Matches("Application/PDF", "%PDF-1.4"u8));
}
