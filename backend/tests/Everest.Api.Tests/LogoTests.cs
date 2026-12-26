using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Everest.Api.Tests;

[Collection(ApiCollection.Name)]
public class LogoTests(ApiFactory factory)
{
    /// <summary>A real 1×1 PNG.</summary>
    public static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFBQIAX8jx0gAAAABJRU5ErkJggg==");

    /// <summary>JPEG magic bytes are enough for the upload check.</summary>
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01];

    public static MultipartFormDataContent Image(byte[] bytes, string contentType = "image/png", string name = "logo.png")
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return new MultipartFormDataContent { { file, "file", name } };
    }

    private async Task<Guid> AgentAsync(HttpClient staff)
    {
        var created = await staff.PostAsJsonAsync("/api/agents", new
        {
            marketId = Everest.Domain.Agents.Market.ArabId,
            fullName = $"وكيل {Guid.NewGuid():N}"[..14], country = "Turkey", city = "Istanbul", phone = "+90 500",
            email = (string?)null, contractStartsOn = (string?)null, contractEndsOn = (string?)null, notes = (string?)null,
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var json = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<Guid> UniversityAsync(HttpClient staff)
    {
        var created = await staff.PostAsJsonAsync("/api/universities", new { name = $"Uni {Guid.NewGuid():N}", country = "Turkey" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var json = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Staff_set_replace_and_remove_an_agent_logo()
    {
        var staff = await factory.NewMarketManagerAsync();
        var agentId = await AgentAsync(staff);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync($"/api/agents/{agentId}/logo")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await staff.PutAsync($"/api/agents/{agentId}/logo", Image(Png))).StatusCode);
        var logo = await staff.GetAsync($"/api/agents/{agentId}/logo");
        Assert.Equal(HttpStatusCode.OK, logo.StatusCode);
        Assert.Equal("image/png", logo.Content.Headers.ContentType!.MediaType);
        Assert.Equal(Png, await logo.Content.ReadAsByteArrayAsync());

        using (var profile = JsonDocument.Parse(await staff.GetStringAsync($"/api/agents/{agentId}")))
        {
            Assert.True(profile.RootElement.GetProperty("hasLogo").GetBoolean());
        }

        Assert.Equal(HttpStatusCode.NoContent,
            (await staff.PutAsync($"/api/agents/{agentId}/logo", Image(Jpeg, "image/jpeg", "logo.jpg"))).StatusCode);
        Assert.Equal("image/jpeg", (await staff.GetAsync($"/api/agents/{agentId}/logo")).Content.Headers.ContentType!.MediaType);

        Assert.Equal(HttpStatusCode.NoContent, (await staff.DeleteAsync($"/api/agents/{agentId}/logo")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync($"/api/agents/{agentId}/logo")).StatusCode);
    }

    [Fact]
    public async Task Logo_must_be_a_small_image()
    {
        var staff = await factory.NewMarketManagerAsync();
        var agentId = await AgentAsync(staff);
        var url = $"/api/agents/{agentId}/logo";

        Assert.Equal(HttpStatusCode.BadRequest, (await staff.PutAsync(url, Image("%PDF-1.4"u8.ToArray(), "application/pdf", "x.pdf"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await staff.PutAsync(url, Image("<svg/>"u8.ToArray(), "image/svg+xml", "x.svg"))).StatusCode);
        // Says PNG, isn't one.
        Assert.Equal(HttpStatusCode.BadRequest, (await staff.PutAsync(url, Image("not an image"u8.ToArray()))).StatusCode);
        var big = new byte[1024 * 1024 + 1];
        Png.CopyTo(big, 0);
        Assert.Equal(HttpStatusCode.BadRequest, (await staff.PutAsync(url, Image(big))).StatusCode);
    }

    [Fact]
    public async Task Agents_read_university_logos_and_only_their_own_logo()
    {
        var staff = await factory.NewMarketManagerAsync();
        var mine = await AgentAsync(staff);
        var other = await AgentAsync(staff);
        var universityId = await UniversityAsync(staff);
        Assert.Equal(HttpStatusCode.NoContent, (await staff.PutAsync($"/api/universities/{universityId}/logo", Image(Png))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await staff.PutAsync($"/api/agents/{mine}/logo", Image(Png))).StatusCode);

        var agent = await factory.NewUserAsync("Agent", mine);
        Assert.Equal(HttpStatusCode.OK, (await agent.GetAsync($"/api/universities/{universityId}/logo")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await agent.GetAsync("/api/portal/logo")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync($"/api/agents/{other}/logo")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.PutAsync($"/api/universities/{universityId}/logo", Image(Png))).StatusCode);

        using var list = JsonDocument.Parse(await staff.GetStringAsync("/api/universities"));
        var row = list.RootElement.EnumerateArray().Single(u => u.GetProperty("id").GetGuid() == universityId);
        Assert.True(row.GetProperty("hasLogo").GetBoolean());

        Assert.Equal(HttpStatusCode.NoContent, (await staff.DeleteAsync($"/api/universities/{universityId}/logo")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await agent.GetAsync($"/api/universities/{universityId}/logo")).StatusCode);
    }
}
