using System.Linq.Expressions;
using Everest.Domain.Students;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Common;

/// <summary>
/// A registration whose application was cancelled is kept with everything on it (R01-04: a documented cancellation,
/// nothing deleted) and counts nowhere: every count, total, list of what is due and report reads the live ones through
/// here, and nothing on a cancelled one changes. The student's page is the one place that still shows it.
/// </summary>
internal static class LiveRegistrations
{
    private static readonly Expression<Func<Installment, bool>> OfLive = i => i.Enrollment.CancelledAt == null;

    public static IQueryable<Enrollment> Live(this IQueryable<Enrollment> registrations) =>
        registrations.Where(e => e.CancelledAt == null);

    public static IQueryable<Installment> Live(this IQueryable<Installment> installments) => installments.Where(OfLive);

    public static IQueryable<PaymentReceipt> Live(this IQueryable<PaymentReceipt> receipts) =>
        receipts.Where(r => r.Installment.Enrollment.CancelledAt == null);

    /// <summary>The agents' shares on registrations that stand: one on a cancelled registration is owed to nobody.</summary>
    public static IQueryable<Commission> Live(this IQueryable<Commission> shares) =>
        shares.Where(c => c.Enrollment.CancelledAt == null);

    /// <summary>The same question about an installment, true only of one on a registration that stands.</summary>
    public static Expression<Func<Installment, bool>> OnLive(Expression<Func<Installment, bool>> question) =>
        Expression.Lambda<Func<Installment, bool>>(
            Expression.AndAlso(OfLive.Body, new Rebind(question.Parameters[0], OfLive.Parameters[0]).Visit(question.Body)),
            OfLive.Parameters);

    /// <summary>Those of the registrations that were cancelled: for marking them where they are still listed.</summary>
    public static async Task<HashSet<Guid>> CancelledAsync(EverestDbContext db, IEnumerable<Guid> enrollmentIds)
    {
        var ids = enrollmentIds.Distinct().ToList();
        return ids.Count == 0
            ? []
            : (await db.Enrollments.Where(e => ids.Contains(e.Id) && e.CancelledAt != null).Select(e => e.Id).ToListAsync()).ToHashSet();
    }

    public static ProblemHttpResult Kept() =>
        Problems.Conflict("registration_cancelled", "This registration was cancelled: it is kept as it was, and nothing on it changes.");

    /// <summary>Refuses a change to the cancelled registration behind the route's <c>id</c>.</summary>
    public static readonly Func<EndpointFilterInvocationContext, EndpointFilterDelegate, ValueTask<object?>> Standing =
        Unless(async (db, id) => (await CancelledAsync(db, [id])).Count > 0);

    /// <summary>Refuses a change to an installment of a cancelled registration: the route's <c>id</c> is the installment's.</summary>
    public static readonly Func<EndpointFilterInvocationContext, EndpointFilterDelegate, ValueTask<object?>> StandingInstallment =
        Unless(async (db, id) => await db.Installments.AnyAsync(i => i.Id == id) && !await db.Installments.Live().AnyAsync(i => i.Id == id));

    private static Func<EndpointFilterInvocationContext, EndpointFilterDelegate, ValueTask<object?>> Unless(
        Func<EverestDbContext, Guid, Task<bool>> cancelled) =>
        async (context, next) =>
            context.HttpContext.Request.RouteValues.TryGetValue("id", out var raw)
            && Guid.TryParse(raw?.ToString(), out var id)
            && await cancelled(context.HttpContext.RequestServices.GetRequiredService<EverestDbContext>(), id)
                ? Kept()
                : await next(context);

    private sealed class Rebind(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : node;
    }
}
