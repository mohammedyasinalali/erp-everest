using System.ComponentModel.DataAnnotations;
using Everest.Api.Auth;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Users;

public record CreateUserRequest(
    [Required, MaxLength(200)] string FullName,
    [Required, EmailAddress, MaxLength(254)] string Email,
    [Required] string Password,
    [Required] string Role,
    Guid? AgentId = null,
    [RegularExpression("^(ar|en|tr)$")] string PreferredLanguage = "ar");

public record UserSummary(
    Guid Id, string FullName, string Email, string Role, Guid? AgentId, bool IsActive, DateTimeOffset? LastSignInAt);

/// <summary>Account management. Admin only.</summary>
internal static class UserEndpoints
{
    public static void MapUserEndpoints(this IEndpointRouteBuilder api)
    {
        var users = api.MapGroup("/users").WithTags("Users").RequireAuthorization(Policies.Admin);

        users.MapGet("/", ListAsync);
        users.MapPost("/", CreateAsync);
        users.MapPost("/{id:guid}/deactivate", (Guid id, HttpContext http, UserManager<ApplicationUser> um) =>
            SetActiveAsync(id, false, http, um));
        users.MapPost("/{id:guid}/activate", (Guid id, HttpContext http, UserManager<ApplicationUser> um) =>
            SetActiveAsync(id, true, http, um));
    }

    private static async Task<Ok<List<UserSummary>>> ListAsync(EverestDbContext db)
    {
        var rows = await (
            from u in db.Users
            join ur in db.UserRoles on u.Id equals ur.UserId into urs
            from ur in urs.DefaultIfEmpty()
            join r in db.Roles on ur.RoleId equals r.Id into rs
            from r in rs.DefaultIfEmpty()
            orderby u.FullName
            select new UserSummary(u.Id, u.FullName, u.Email!, r.Name ?? "", u.AgentId, u.IsActive, u.LastSignInAt))
            .ToListAsync();
        return TypedResults.Ok(rows);
    }

    private static async Task<Results<Created<UserSummary>, ValidationProblem>> CreateAsync(
        CreateUserRequest request, UserManager<ApplicationUser> userManager, EverestDbContext db)
    {
        var errors = new Dictionary<string, string[]>();
        if (!Roles.All.Contains(request.Role))
        {
            errors["role"] = [$"Role must be one of: {string.Join(", ", Roles.All)}."];
        }
        else if (request.Role == Roles.Agent)
        {
            if (request.AgentId is not { } agentId || !await db.Agents.AnyAsync(a => a.Id == agentId))
            {
                errors["agentId"] = ["An agent account must be linked to an existing agent."];
            }
            else if (await db.Users.AnyAsync(u => u.AgentId == agentId))
            {
                errors["agentId"] = ["This agent already has an account."];
            }
        }
        else if (request.AgentId is not null)
        {
            errors["agentId"] = ["Only agent accounts can be linked to an agent."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var user = new ApplicationUser
        {
            FullName = request.FullName.Trim(),
            Email = request.Email.Trim(),
            UserName = request.Email.Trim(),
            AgentId = request.AgentId,
            PreferredLanguage = request.PreferredLanguage,
        };

        await using var tx = await db.Database.BeginTransactionAsync();
        var result = await userManager.CreateAsync(user, request.Password);
        if (result.Succeeded)
        {
            result = await userManager.AddToRoleAsync(user, request.Role);
        }

        if (!result.Succeeded)
        {
            return TypedResults.ValidationProblem(result.ToErrorDictionary());
        }

        await tx.CommitAsync();
        var summary = new UserSummary(user.Id, user.FullName, user.Email, request.Role, user.AgentId, user.IsActive, null);
        return TypedResults.Created($"/api/users/{user.Id}", summary);
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem>> SetActiveAsync(
        Guid id, bool active, HttpContext http, UserManager<ApplicationUser> userManager)
    {
        var user = await userManager.FindByIdAsync(id.ToString());
        if (user is null)
        {
            return TypedResults.NotFound();
        }

        if (!active && userManager.GetUserId(http.User) == user.Id.ToString())
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["id"] = ["You cannot deactivate your own account."],
            });
        }

        user.IsActive = active;
        await userManager.UpdateAsync(user);
        // Invalidates the user's existing sessions.
        await userManager.UpdateSecurityStampAsync(user);
        return TypedResults.NoContent();
    }
}
