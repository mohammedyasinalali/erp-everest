using Everest.Api.Agents;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Files;
using Everest.Domain.Files;
using Everest.Infrastructure.Files;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Programs;

/// <summary>
/// Logos of the company (sign-in page, menu, browser tab, PDFs), of agents (on the PDFs they download) and of
/// universities (in the fees catalog).
/// </summary>
internal static class LogoEndpoints
{
    public static void MapLogoEndpoints(this IEndpointRouteBuilder api)
    {
        var company = api.MapGroup("/company/logo").WithTags("Logos");
        // Anyone, signed in or not: the sign-in page shows it.
        company.MapGet("/", async (EverestDbContext db, IFileStorage storage, HttpContext http) =>
        {
            // Changed from the settings page now and then: always ask whether it changed.
            http.Response.Headers.CacheControl = "no-cache";
            return await ServeAsync(await CompanyLogoIdAsync(db), db, storage, http);
        }).AllowAnonymous();
        company.MapPut("/", (IFormFile? file, EverestDbContext db, IFileStorage storage) =>
            SetCompanyLogoAsync(file, db, storage)).DisableAntiforgery().RequireAuthorization(Policies.Admin);
        company.MapDelete("/", (EverestDbContext db, IFileStorage storage) =>
            SetCompanyLogoAsync(null, db, storage, remove: true)).RequireAuthorization(Policies.Admin);

        var agents = api.MapGroup("/agents/{id:guid}/logo").WithTags("Logos").RequireAuthorization(Policies.Staff);
        agents.MapGet("/", async (Guid id, EverestDbContext db, IFileStorage storage, HttpContext http) =>
            await ServeAsync(await db.Agents.Where(a => a.Id == id).Select(a => a.LogoFileId).SingleOrDefaultAsync(), db, storage, http));
        // The logo goes on the price lists the agent hands out: changed by those who change the agent, in their market.
        var manageAgent = Policies.For(Permissions.ManageAgents);
        agents.MapPut("/", (Guid id, IFormFile? file, EverestDbContext db, IFileStorage storage) =>
            SetAgentLogoAsync(id, file, db, storage)).DisableAntiforgery()
            .RequireAuthorization(manageAgent).AddEndpointFilter(MarketScope.Filter(MarketScope.OfAgent));
        agents.MapDelete("/", (Guid id, EverestDbContext db, IFileStorage storage) => SetAgentLogoAsync(id, null, db, storage, remove: true))
            .RequireAuthorization(manageAgent).AddEndpointFilter(MarketScope.Filter(MarketScope.OfAgent));

        api.MapGet("/portal/logo", async (HttpContext http, EverestDbContext db, IFileStorage storage) =>
        {
            var agentId = http.User.AgentId();
            return await ServeAsync(await db.Agents.Where(a => a.Id == agentId).Select(a => a.LogoFileId).SingleOrDefaultAsync(), db, storage, http);
        }).WithTags("Logos").RequireAuthorization(Policies.Agent);

        var universities = api.MapGroup("/universities/{id:guid}/logo").WithTags("Logos");
        // Any signed-in user: agents see university logos in the catalog.
        universities.MapGet("/", async (Guid id, EverestDbContext db, IFileStorage storage, HttpContext http) =>
            await ServeAsync(await db.Universities.Where(u => u.Id == id).Select(u => u.LogoFileId).SingleOrDefaultAsync(), db, storage, http));
        var keepCatalog = Policies.For(Permissions.ManagePrograms);
        universities.MapPut("/", (Guid id, IFormFile? file, EverestDbContext db, IFileStorage storage) =>
            SetUniversityLogoAsync(id, file, db, storage)).DisableAntiforgery().RequireAuthorization(keepCatalog);
        universities.MapDelete("/", (Guid id, EverestDbContext db, IFileStorage storage) =>
            SetUniversityLogoAsync(id, null, db, storage, remove: true)).RequireAuthorization(keepCatalog);
    }

    /// <summary>The company's uploaded logo, or null when none was uploaded.</summary>
    public static Task<Guid?> CompanyLogoIdAsync(EverestDbContext db) =>
        db.CompanyProfiles.Select(p => p.LogoFileId).FirstOrDefaultAsync();

    /// <summary>The company's logo for a PDF: the uploaded one, or the built-in one.</summary>
    public static async Task<byte[]> CompanyLogoAsync(EverestDbContext db, IFileStorage storage) =>
        await ReadAsync(db, storage, await CompanyLogoIdAsync(db)) ?? ProgramsPdf.EverestLogo;

    /// <summary>The bytes of a logo, or null when there is none (or its file is gone). Used by the PDF.</summary>
    public static async Task<byte[]?> ReadAsync(EverestDbContext db, IFileStorage storage, Guid? fileId)
    {
        if (fileId is null)
        {
            return null;
        }

        var key = await db.StoredFiles.Where(f => f.Id == fileId).Select(f => f.StorageKey).SingleOrDefaultAsync();
        await using var stream = key is null ? null : await storage.OpenReadAsync(key);
        if (stream is null)
        {
            return null;
        }

        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy);
        return copy.ToArray();
    }

    private static async Task<Results<FileStreamHttpResult, NotFound>> ServeAsync(
        Guid? fileId, EverestDbContext db, IFileStorage storage, HttpContext http)
    {
        http.Response.Headers.XContentTypeOptions = "nosniff";
        var file = fileId is null ? null : await db.StoredFiles.AsNoTracking().SingleOrDefaultAsync(f => f.Id == fileId);
        var stream = file is null ? null : await storage.OpenReadAsync(file.StorageKey);
        return stream is null ? TypedResults.NotFound() : TypedResults.File(stream, file!.ContentType);
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem>> SetCompanyLogoAsync(
        IFormFile? upload, EverestDbContext db, IFileStorage storage, bool remove = false)
    {
        var profile = await db.CompanyProfiles.FirstOrDefaultAsync();
        if (profile is null)
        {
            profile = new Everest.Domain.Operations.CompanyProfile();
            db.CompanyProfiles.Add(profile);
        }

        return await ReplaceAsync(profile.LogoFileId, profile.SetLogo, "logos/company", upload, remove, db, storage);
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem>> SetAgentLogoAsync(
        Guid id, IFormFile? upload, EverestDbContext db, IFileStorage storage, bool remove = false)
    {
        var agent = await db.Agents.SingleOrDefaultAsync(a => a.Id == id);
        return agent is null
            ? TypedResults.NotFound()
            : await ReplaceAsync(agent.LogoFileId, agent.SetLogo, $"logos/agents/{id}", upload, remove, db, storage);
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem>> SetUniversityLogoAsync(
        Guid id, IFormFile? upload, EverestDbContext db, IFileStorage storage, bool remove = false)
    {
        var university = await db.Universities.SingleOrDefaultAsync(u => u.Id == id);
        return university is null
            ? TypedResults.NotFound()
            : await ReplaceAsync(university.LogoFileId, university.SetLogo, $"logos/universities/{id}", upload, remove, db, storage);
    }

    /// <summary>Stores the new logo (or none), then deletes the old file's row and bytes.</summary>
    private static async Task<Results<NoContent, NotFound, ValidationProblem>> ReplaceAsync(
        Guid? oldFileId, Action<StoredFile?> setLogo, string folder, IFormFile? upload, bool remove,
        EverestDbContext db, IFileStorage storage)
    {
        StoredFile? created = null;
        if (!remove)
        {
            var saved = await FileUploads.SaveImageAsync(upload, folder, storage);
            if (saved.Error is { } error)
            {
                return Problems.Validation("file", error);
            }

            created = saved.File!;
            db.StoredFiles.Add(created);
        }

        var old = oldFileId is null ? null : await db.StoredFiles.SingleOrDefaultAsync(f => f.Id == oldFileId);
        setLogo(created);
        try
        {
            await db.SaveChangesAsync();
            if (old is not null)
            {
                db.StoredFiles.Remove(old);
                await db.SaveChangesAsync();
                await storage.DeleteAsync(old.StorageKey);
            }
        }
        catch
        {
            if (created is not null)
            {
                await storage.DeleteAsync(created.StorageKey);
            }

            throw;
        }

        return TypedResults.NoContent();
    }
}
