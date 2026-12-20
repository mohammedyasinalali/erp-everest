using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using UglyToad.PdfPig;

namespace Everest.Api.Tests;

/// <summary>The company's logo, uploaded from the settings page so it never sits in the code.</summary>
[Collection(ApiCollection.Name)]
public class CompanyLogoTests(ApiFactory factory)
{
    private static readonly byte[] Webp =
        [0x52, 0x49, 0x46, 0x46, 0x1A, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50, 0x56, 0x50, 0x38, 0x4C];

    /// <summary>The widths of the pictures in a programs PDF, to tell the uploaded 1×1 logo from the built-in one.</summary>
    private static async Task<List<int>> PdfImageWidthsAsync(HttpClient staff)
    {
        var created = await staff.PostAsJsonAsync("/api/universities", new { name = $"Logo Uni {Guid.NewGuid():N}", country = "Turkey" });
        using var json = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var universityId = json.RootElement.GetProperty("id").GetGuid();
        var pdf = await staff.GetByteArrayAsync($"/api/programs/pdf?university={universityId}&lang=en");
        using var document = PdfDocument.Open(pdf);
        return document.GetPages().SelectMany(p => p.GetImages()).Select(i => i.WidthInSamples).ToList();
    }

    [Fact]
    public async Task Management_uploads_the_logo_everyone_sees_it_and_the_pdf_uses_it()
    {
        var admin = await factory.AdminAsync();
        var signedOut = factory.CreateClient();
        var staff = await factory.NewUserAsync("Staff", position: "Marketing");

        // Start from no logo, whatever an earlier run left.
        await admin.DeleteAsync("/api/company/logo");
        Assert.Equal(HttpStatusCode.NotFound, (await signedOut.GetAsync("/api/company/logo")).StatusCode);
        Assert.DoesNotContain(1, await PdfImageWidthsAsync(admin));

        // Only management changes it.
        Assert.Equal(HttpStatusCode.Unauthorized, (await signedOut.PutAsync("/api/company/logo", LogoTests.Image(LogoTests.Png))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PutAsync("/api/company/logo", LogoTests.Image(LogoTests.Png))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.DeleteAsync("/api/company/logo")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PutAsync("/api/company/logo", LogoTests.Image("not an image"u8.ToArray()))).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsync("/api/company/logo", LogoTests.Image(LogoTests.Png))).StatusCode);

        // The sign-in page shows it before anyone signs in.
        var logo = await signedOut.GetAsync("/api/company/logo");
        Assert.Equal(HttpStatusCode.OK, logo.StatusCode);
        Assert.Equal("image/png", logo.Content.Headers.ContentType!.MediaType);
        Assert.Equal(LogoTests.Png, await logo.Content.ReadAsByteArrayAsync());
        Assert.Contains("no-cache", logo.Headers.CacheControl!.ToString());

        // The company's PDFs carry it instead of the built-in one.
        Assert.Contains(1, await PdfImageWidthsAsync(admin));

        // Replacing it keeps one logo; a WebP is fine too.
        Assert.Equal(HttpStatusCode.NoContent,
            (await admin.PutAsync("/api/company/logo", LogoTests.Image(Webp, "image/webp", "logo.webp"))).StatusCode);
        Assert.Equal("image/webp", (await signedOut.GetAsync("/api/company/logo")).Content.Headers.ContentType!.MediaType);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync("/api/company/logo")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await signedOut.GetAsync("/api/company/logo")).StatusCode);
    }
}
