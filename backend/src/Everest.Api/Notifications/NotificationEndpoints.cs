using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Domain.Notifications;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Notifications;

public record NotificationDto(
    Guid Id, NotificationType Type, Dictionary<string, string> Data, string? Link, DateTimeOffset CreatedAt, bool IsRead);

public record NotificationsResponse(int Unread, List<NotificationDto> Items);

/// <summary>The bell: every signed-in user sees only their own notifications.</summary>
internal static class NotificationEndpoints
{
    private const int PageSize = 30;

    public static void MapNotificationEndpoints(this IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/notifications").WithTags("Notifications").OwnInHandover();
        group.MapGet("/", ListAsync);
        group.MapPost("/{id:guid}/read", ReadAsync);
        group.MapPost("/read-all", ReadAllAsync);
    }

    private static async Task<Ok<NotificationsResponse>> ListAsync(HttpContext http, EverestDbContext db)
    {
        var userId = http.User.UserId();
        var mine = db.Notifications.AsNoTracking().Where(n => n.UserId == userId);
        var items = await mine.OrderByDescending(n => n.CreatedAt).Take(PageSize)
            .Select(n => new NotificationDto(n.Id, n.Type, n.Data, n.Link, n.CreatedAt, n.ReadAt != null))
            .ToListAsync();
        var unread = await mine.CountAsync(n => n.ReadAt == null);
        return TypedResults.Ok(new NotificationsResponse(unread, items));
    }

    private static async Task<Results<NoContent, NotFound>> ReadAsync(Guid id, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var userId = http.User.UserId();
        var notification = await db.Notifications.SingleOrDefaultAsync(n => n.Id == id && n.UserId == userId);
        if (notification is null)
        {
            return TypedResults.NotFound();
        }

        notification.MarkRead(clock.Now);
        await db.SaveChangesAsync();
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> ReadAllAsync(HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var userId = http.User.UserId();
        var now = clock.Now.ToUniversalTime();
        await db.Notifications.Where(n => n.UserId == userId && n.ReadAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, now));
        return TypedResults.NoContent();
    }
}
