using System.Net;

namespace Everest.Api.Tests;

/// <summary>Papers on a student's file, which every application needs first.</summary>
internal static class TestPapers
{
    public static readonly string[] Bachelor = ["Passport", "NationalId", "Diploma", "Transcript"];

    /// <summary>A passport number nobody has: a file isn't opened without one (R01-01).</summary>
    public static string NewPassport() => $"T{Guid.NewGuid():N}"[..14].ToUpperInvariant();

    /// <summary><paramref name="student"/> is <c>/api/students/{id}</c> or <c>/api/portal/students/{id}</c>; no kinds: a bachelor's papers.</summary>
    public static async Task UploadAsync(HttpClient client, string student, params string[] kinds)
    {
        foreach (var kind in kinds.Length == 0 ? Bachelor : kinds)
        {
            var response = await client.PostAsync($"{student}/files", Scan(kind));
            Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        }
    }

    public static MultipartFormDataContent Scan(string kind)
    {
        var file = new ByteArrayContent("%PDF-1.4 scan"u8.ToArray());
        file.Headers.ContentType = new("application/pdf");
        return new MultipartFormDataContent { { new StringContent(kind), "kind" }, { file, "file", "scan.pdf" } };
    }
}
