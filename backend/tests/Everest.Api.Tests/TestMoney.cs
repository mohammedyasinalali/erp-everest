using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Everest.Api.Commissions;
using Everest.Api.Treasury;
using static Everest.Api.Tests.PartnersTests;

namespace Everest.Api.Tests;

/// <summary>Safes, movements and collections, as the treasury's rules want them entered.</summary>
internal static class TestMoney
{
    /// <summary>The seeded general cost centre, for spending whose centre doesn't matter to the test.</summary>
    public static async Task<Guid> GeneralCentreAsync(HttpClient finance) =>
        (await ReadAsync<List<CostCentreRow>>(await finance.GetAsync("/api/treasury/budgets/cost-centres"))).Single(c => c.Code == "GEN").Id;

    /// <summary>A new safe holding <paramref name="opening"/>.</summary>
    public static async Task<Guid> SafeAsync(ApiFactory factory, decimal opening, string currency = "USD")
    {
        var ceo = await factory.AdminAsync();
        var holder = (await ceo.GetFromJsonAsync<Everest.Api.Auth.CurrentUser>("/api/auth/me", Json))!.Id;
        return (await ReadAsync<LocationRow>(await ceo.PostAsJsonAsync("/api/treasury/locations", new
        {
            name = $"Safe {Guid.NewGuid():N}"[..30],
            kind = "Safe",
            currency,
            holderId = holder,
            openingBalance = opening,
            openedOn = "2026-11-16",
        }), HttpStatusCode.Created)).Id;
    }

    public static async Task<decimal> BalanceAsync(HttpClient client, Guid location) =>
        (await ReadAsync<LocationView>(await client.GetAsync($"/api/treasury/locations/{location}"))).Location.Balance;

    /// <summary>A multipart form of the given fields; the nulls are left out.</summary>
    public static MultipartFormDataContent Form(params (string Name, object? Value)[] fields)
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, value) in fields)
        {
            if (value is not null)
            {
                form.Add(new StringContent(Convert.ToString(value, CultureInfo.InvariantCulture)!), name);
            }
        }

        return form;
    }

    /// <summary>What the partner paid. Cash goes into <paramref name="safe"/>, or is a receipt already entered.</summary>
    public static Task<HttpResponseMessage> CollectAsync(
        HttpClient finance, string commissionUrl, string kind, decimal amount, Guid? safe = null, Guid? receipt = null, string? note = null) =>
        finance.PostAsync($"{commissionUrl}/collections", Form(
            ("kind", kind), ("amount", amount), ("locationId", safe), ("movementId", receipt), ("note", note),
            ("exceptionReason", safe is null ? null : "Bank slip to follow")));

    /// <summary>Proves the agreement's conditions, each by a reference; returns the commission after the last.</summary>
    public static async Task<CommissionDetail> ProveAsync(HttpClient finance, string commissionUrl, params string[] conditions)
    {
        CommissionDetail? after = null;
        foreach (var condition in conditions)
        {
            after = await ReadAsync<CommissionDetail>(await finance.PostAsync($"{commissionUrl}/evidence", Form(
                ("condition", condition), ("provenOn", "2026-11-10"), ("reference", $"REF {condition}"))));
        }

        return after!;
    }

    public static async Task<CommissionDetail> ClaimAsync(HttpClient finance, string commissionUrl, string reason, string details) =>
        await ReadAsync<CommissionDetail>(await finance.PostAsync($"{commissionUrl}/claims", Form(("reason", reason), ("details", details))));

    /// <summary>The body of a payout paid from safes that hold enough for it.</summary>
    public static async Task<object> PayoutAsync(ApiFactory factory, decimal usd = 100_000, decimal eur = 0)
    {
        var from = new List<object> { new { currency = "USD", locationId = await SafeAsync(factory, usd) } };
        if (eur > 0)
        {
            from.Add(new { currency = "EUR", locationId = await SafeAsync(factory, eur, "EUR"), usdRate = 0.9 });
        }

        return new { from };
    }

    public static MultipartFormDataContent WithPdf(this MultipartFormDataContent form, string name = "proof.pdf")
    {
        var pdf = new ByteArrayContent("%PDF-1.4 proof"u8.ToArray());
        pdf.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(pdf, "file", name);
        return form;
    }
}
