using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Domain.Common;
using Everest.Domain.Treasury;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Treasury;

public record AssetRow(
    Guid Id, CompanyAssetKind Kind, string Name, string? Place, Guid? ResponsibleId, string? Responsible, DateOnly PurchasedOn, decimal Cost,
    decimal Value, Currency Currency, string? LegacyRef, string? Note, DateOnly? RemovedOn, string? RemoveReason);

/// <param name="People">Who can be responsible for one.</param>
public record AssetsView(DateOnly Today, List<MoneyDto> Totals, List<AssetRow> Items, List<HolderOption> People);

public record SaveAssetRequest(
    CompanyAssetKind Kind, string? Name, string? Place, Guid? ResponsibleId, decimal Value, string? Note, DateOnly? PurchasedOn = null,
    decimal Cost = 0, Currency Currency = Currency.USD, string? LegacyRef = null);

public record RemoveAssetRequest(DateOnly? On, string? Reason);

/// <summary>What the company owns besides cash, debts and grants (owner spec R08-01). Finance enters; the deputy and the CEO remove.</summary>
internal static class AssetEndpoints
{
    public static void MapAssetEndpoints(this IEndpointRouteBuilder api)
    {
        var assets = api.MapGroup("/treasury/assets").WithTags("Treasury").RequireAuthorization(Policies.For(Permissions.ViewTreasury));
        var record = Policies.For(Permissions.RecordCash);
        assets.MapGet("/", ListAsync);
        assets.MapPost("/", CreateAsync).RequireAuthorization(record);
        assets.MapPut("/{id:guid}", UpdateAsync).RequireAuthorization(record);
        assets.MapPost("/{id:guid}/remove", RemoveAsync).RequireAuthorization(Policies.For(Permissions.SuperviseTreasury));
    }

    private static async Task<Ok<AssetsView>> ListAsync(EverestDbContext db, CompanyClock clock)
    {
        var items = await RowsAsync(db, db.CompanyAssets);
        return TypedResults.Ok(new AssetsView(
            clock.Today,
            items.Where(a => a.RemovedOn is null).GroupBy(a => a.Currency).OrderBy(g => g.Key).Select(g => new MoneyDto(g.Sum(a => a.Value), g.Key)).ToList(),
            items,
            await People(db).ToListAsync()));
    }

    /// <summary>The employees with a login.</summary>
    private static IQueryable<HolderOption> People(EverestDbContext db) =>
        from e in db.Employees.AsNoTracking()
        join u in db.Users on e.UserId equals u.Id
        where u.IsActive
        orderby u.FullName
        select new HolderOption(u.Id, u.FullName);

    private static async Task<List<AssetRow>> RowsAsync(EverestDbContext db, IQueryable<CompanyAsset> query)
    {
        var list = await query.AsNoTracking().OrderBy(a => a.RemovedOn != null).ThenByDescending(a => a.PurchasedOn).ToListAsync();
        var ids = list.Select(a => a.ResponsibleId).OfType<Guid>().Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        return list.Select(a => new AssetRow(
            a.Id, a.Kind, a.Name, a.Place, a.ResponsibleId, a.ResponsibleId is { } r ? users.GetValueOrDefault(r) : null, a.PurchasedOn, a.Cost,
            a.Value, a.Currency, a.LegacyRef, a.Note, a.RemovedOn, a.RemoveReason)).ToList();
    }

    private static async Task<ValidationProblem?> ResponsibleProblemAsync(EverestDbContext db, Guid? id) =>
        id is { } user && !await db.Employees.AnyAsync(e => e.UserId == user)
            ? Problems.Validation("responsibleId", "Choose an employee with an account.")
            : null;

    private static async Task<Results<Created<AssetRow>, ValidationProblem>> CreateAsync(
        SaveAssetRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var bought = request.PurchasedOn ?? clock.Today;
        if (bought > clock.Today)
        {
            return Problems.Validation("purchasedOn", "The date can't be in the future.");
        }

        var legacy = string.IsNullOrWhiteSpace(request.LegacyRef) ? null : request.LegacyRef.Trim();
        if (legacy is not null && await db.CompanyAssets.AnyAsync(a => a.LegacyRef == legacy))
        {
            return Problems.Validation("legacyRef", "This old balance was already brought in.");
        }

        if (await ResponsibleProblemAsync(db, request.ResponsibleId) is { } responsible)
        {
            return responsible;
        }

        try
        {
            var asset = new CompanyAsset(request.Kind, request.Name, request.Place, request.ResponsibleId, bought, request.Cost, request.Value,
                request.Currency, legacy, request.Note, http.User.UserId());
            db.CompanyAssets.Add(asset);
            await db.SaveChangesAsync();
            return TypedResults.Created($"/api/treasury/assets/{asset.Id}", (await RowsAsync(db, db.CompanyAssets.Where(a => a.Id == asset.Id))).Single());
        }
        catch (DomainException ex)
        {
            return Problems.Validation("asset", ex);
        }
    }

    private static async Task<Results<Ok<AssetRow>, NotFound, ValidationProblem>> UpdateAsync(Guid id, SaveAssetRequest request, EverestDbContext db) =>
        await ResponsibleProblemAsync(db, request.ResponsibleId) is { } responsible
            ? responsible
            : await ChangeAsync(db, id, a => a.Update(request.Kind, request.Name, request.Place, request.ResponsibleId, request.Value, request.Note));

    private static async Task<Results<Ok<AssetRow>, NotFound, ValidationProblem>> RemoveAsync(
        Guid id, RemoveAssetRequest request, EverestDbContext db, CompanyClock clock)
    {
        var day = request.On ?? clock.Today;
        return day > clock.Today
            ? Problems.Validation("on", "The date can't be in the future.")
            : string.IsNullOrWhiteSpace(request.Reason)
                ? Problems.Validation("reason", "Say what happened to it.")
                : await ChangeAsync(db, id, a => a.Remove(day, request.Reason));
    }

    private static async Task<Results<Ok<AssetRow>, NotFound, ValidationProblem>> ChangeAsync(EverestDbContext db, Guid id, Action<CompanyAsset> change)
    {
        var asset = await db.CompanyAssets.SingleOrDefaultAsync(a => a.Id == id);
        if (asset is null)
        {
            return TypedResults.NotFound();
        }

        try
        {
            change(asset);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("asset", ex);
        }

        await db.SaveChangesAsync();
        return TypedResults.Ok((await RowsAsync(db, db.CompanyAssets.Where(a => a.Id == id))).Single());
    }
}
