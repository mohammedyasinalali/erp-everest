using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Everest.Api.Employees;
using Everest.Api.Payroll;
using Everest.Api.Treasury;
using Everest.Domain.Notifications;
using Everest.Domain.Payroll;
using Everest.Domain.Treasury;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Everest.Api.Tests.ObligationTests;
using static Everest.Api.Tests.PartnersTests;

namespace Everest.Api.Tests;

/// <summary>Payroll (owner spec R09-02, R09-03). The figures are the spec's own made-up ones.</summary>
[Collection(ApiCollection.Name)]
public class PayrollTests(ApiFactory factory)
{
    private Task<HttpClient> DeputyAsync() => factory.NewUserAsync("Admin", position: "Deputy");

    private static async Task<EmployeeProfile> EmployeeAsync(HttpClient ceo, string hiredOn, Guid? userId = null) =>
        await ReadAsync<EmployeeProfile>(await ceo.PostAsJsonAsync("/api/employees", new
        {
            fullName = $"موظف {Guid.NewGuid():N}"[..14],
            jobTitle = "موظف",
            department = "Admissions",
            phone = "+90 555 000 00 00",
            hiredOn,
            annualLeaveDays = 14,
            userId,
        }), HttpStatusCode.Created);

    private static Task<HttpResponseMessage> ContractAsync(HttpClient client, Guid employee, string from, decimal monthly, string currency = "USD", int delay = 5) =>
        client.PostAsJsonAsync($"/api/payroll/employees/{employee}/contracts", new
        {
            effectiveFrom = from, monthlyAmount = monthly, currency, payDelayDays = delay, note = "made up",
        });

    private static Task<HttpResponseMessage> ItemAsync(HttpClient client, Guid employee, string month, string kind, decimal amount) =>
        client.PostAsJsonAsync("/api/payroll/items", new { employeeId = employee, month, kind, amount, note = "made up" });

    private static async Task<MonthView> MonthAsync(HttpClient client, string month) =>
        await ReadAsync<MonthView>(await client.GetAsync($"/api/payroll/months/{month}"));

    /// <summary>How a close came back: its status, the refusal's code, and whose pay it says is in the way.</summary>
    private static async Task<(HttpStatusCode Status, string? Code, string[] Who)> ClosingAsync(HttpClient client, string month)
    {
        var response = await client.PostAsync($"/api/payroll/months/{month}/close", null);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        string[] who = body.TryGetProperty("employees", out var names) ? [.. names.EnumerateArray().Select(e => e.GetString()!)] : [];
        return (response.StatusCode, body.TryGetProperty("code", out var code) ? code.GetString() : null, who);
    }

    [Fact]
    public async Task A_month_closes_on_its_actual_days_is_paid_through_the_treasury_and_is_corrected_by_an_adjustment()
    {
        var ceo = await factory.AdminAsync();
        var deputy = await DeputyAsync();
        var staff = await factory.NewUserAsync("Staff");
        var staffId = await IdOfAsync(staff);
        var employee = await EmployeeAsync(ceo, "2026-10-17", staffId);

        // The deputy's contract waits for the CEO: until then nothing is due (R09-01).
        var contract = await ReadAsync<ContractRow>(await ContractAsync(deputy, employee.Id, "2026-10-17", 3100), HttpStatusCode.Created);
        Assert.Equal(PayApproval.Pending, contract.Approval);

        // R09-02: October doesn't close over a contract nobody decided on. Once it's closed nothing in it can be approved, so
        // the employee would be left without a payslip for it, and without a word. It says whose contract is in the way.
        var early = await ClosingAsync(deputy, "2026-10");
        Assert.Equal((HttpStatusCode.Conflict, "contract_pending"), (early.Status, early.Code));
        Assert.Contains(employee.FullName, early.Who);
        var open = await MonthAsync(deputy, "2026-10");
        Assert.Equal("contract_pending", open.CannotClose);
        var row = open.Rows.Single(r => r.EmployeeId == employee.Id);
        Assert.Equal(("no_contract", true), (row.Problem, row.ContractWaiting));
        Assert.Equal(HttpStatusCode.Forbidden, (await deputy.PostAsJsonAsync($"/api/payroll/contracts/{contract.Id}/decide", new { approve = true })).StatusCode);
        var approvals = await ReadAsync<ApprovalsView>(await ceo.GetAsync("/api/payroll/approvals"));
        Assert.Contains(approvals.Contracts, c => c.Contract.Id == contract.Id);
        await ReadAsync<ContractRow>(await ceo.PostAsJsonAsync($"/api/payroll/contracts/{contract.Id}/decide", new { approve = true }));

        // R09-02: 3100 for a 31-day month, starting on the 17th, gives 1500 for 15 days.
        row = (await MonthAsync(deputy, "2026-10")).Rows.Single(r => r.EmployeeId == employee.Id);
        Assert.Equal((31, 15, 1500m, (string?)null, false), (row.DaysInMonth, row.PaidDays, row.Net, row.Problem, row.ContractWaiting));

        // R09-03: a manager's contract keeps the salary, the drawing, the share and the guarantee apart.
        var manager = await EmployeeAsync(ceo, "2026-10-01");
        var terms = await ReadAsync<ContractRow>(await ceo.PostAsJsonAsync($"/api/payroll/employees/{manager.Id}/contracts", new
        {
            effectiveFrom = "2026-10-01", monthlyAmount = 3000, currency = "USD", payDelayDays = 5, monthlyDrawing = 500, sharePercent = 10,
            shareBasis = "Season profit", guarantee = 800,
        }), HttpStatusCode.Created);
        Assert.Equal((500m, 10m, "Season profit", 800m), (terms.MonthlyDrawing, terms.SharePercent!.Value, terms.ShareBasis, terms.Guarantee!.Value));
        Task<HttpResponseMessage> Share(HttpClient client, Guid who, decimal profit) => client.PostAsJsonAsync("/api/payroll/items", new
        {
            employeeId = who, month = "2026-11-01", kind = "Share", profit, shareFrom = "2026-10-01", shareTo = "2026-10-01", note = "October",
        });
        Assert.Equal("share_open", await CodeAsync(await Share(deputy, manager.Id, 20000)));

        // Pending overtime and a contested incentive aren't carried (R09-03).
        var overtime = await ReadAsync<ItemRow>(await ItemAsync(deputy, employee.Id, "2026-10-01", "Overtime", 200), HttpStatusCode.Created);
        var incentive = await ReadAsync<ItemRow>(await ItemAsync(ceo, employee.Id, "2026-10-01", "Incentive", 500), HttpStatusCode.Created);
        Assert.Equal((PayApproval.Pending, PayApproval.Approved), (overtime.Approval, incentive.Approval));
        Assert.Equal(2000m, (await MonthAsync(deputy, "2026-10")).Rows.Single(r => r.EmployeeId == employee.Id).Net);
        await ReadAsync<ItemRow>(await deputy.PostAsJsonAsync($"/api/payroll/items/{incentive.Id}/dispute", new { note = "the target is contested" }));
        Assert.Equal(1500m, (await MonthAsync(deputy, "2026-10")).Rows.Single(r => r.EmployeeId == employee.Id).Net);

        // Someone who worked the month with no contract at all, and someone who left on its last day with an incentive
        // still contested.
        var unpaid = await EmployeeAsync(ceo, "2026-10-01");
        var leaver = await EmployeeAsync(ceo, "2026-10-01");
        await ReadAsync<ContractRow>(await ContractAsync(ceo, leaver.Id, "2026-10-01", 3100), HttpStatusCode.Created);
        var owed = await ReadAsync<ItemRow>(await ItemAsync(ceo, leaver.Id, "2026-10-01", "Incentive", 400), HttpStatusCode.Created);
        await ReadAsync<ItemRow>(await deputy.PostAsJsonAsync($"/api/payroll/items/{owed.Id}/dispute", new { note = "the count is contested" }));
        var departure = await ReadAsync<DepartureView>(
            await ceo.PostAsJsonAsync($"/api/employees/{leaver.Id}/departure", new { lastDay = "2026-10-31" }), HttpStatusCode.Created);
        await ReadAsync<DepartureView>(await ceo.PostAsJsonAsync($"/api/departures/{departure.Id}/decide", new { decision = "Stop" }));
        await ReadAsync<DepartureView>(await ceo.PostAsJsonAsync($"/api/departures/{departure.Id}/complete", new { }));

        // A month closes on its last day or after, in order.
        Assert.Equal("not_ended", await CodeAsync(await deputy.PostAsync("/api/payroll/months/2026-11/close", null)));

        // Nor does it close over an item that waits for the CEO: closed, it could never be approved or refused.
        var waiting = await ClosingAsync(deputy, "2026-10");
        Assert.Equal((HttpStatusCode.Conflict, "items_pending"), (waiting.Status, waiting.Code));
        Assert.Contains(employee.FullName, waiting.Who);
        Assert.Equal("items_pending", (await MonthAsync(deputy, "2026-10")).CannotClose);
        await ReadAsync<ItemRow>(await ceo.PostAsJsonAsync($"/api/payroll/items/{overtime.Id}/decide", new { approve = false, note = "not agreed beforehand" }));
        Assert.Null((await MonthAsync(deputy, "2026-10")).CannotClose);

        // What's contested doesn't hold the month up, and isn't paid with it.
        var closed = await ReadAsync<MonthView>(await deputy.PostAsync("/api/payroll/months/2026-10/close", null));
        Assert.True(closed.Closed);
        row = closed.Rows.Single(r => r.EmployeeId == employee.Id);
        Assert.Equal((1500m, new DateOnly(2026, 11, 5), 0m), (row.Net, row.DueOn, row.Paid));
        Assert.Equal("closed", await CodeAsync(await deputy.PostAsync("/api/payroll/months/2026-10/close", null)));

        // R09-03: nothing undecided stays behind in a month that can't change any more. The contested incentives moved into
        // November, still contested and still unpaid, to be settled or refused there.
        Assert.All(closed.Items, i => Assert.True(i.Approval == PayApproval.Rejected || i.PayslipId is not null, $"{i.Kind} {i.Amount} was left undecided"));
        Assert.DoesNotContain((await ReadAsync<ApprovalsView>(await ceo.GetAsync("/api/payroll/approvals"))).Items, i => i.Month == closed.Month);
        var november = await MonthAsync(deputy, "2026-11");
        var carried = november.Items.SingleOrDefault(i => i.Id == incentive.Id);
        Assert.NotNull(carried);
        Assert.Equal((new DateOnly(2026, 11, 1), PayApproval.Approved, true, (Guid?)null), (carried.Month, carried.Approval, carried.Disputed, carried.PayslipId));
        Assert.Equal(3100m, november.Rows.Single(r => r.EmployeeId == employee.Id).Net);
        Assert.DoesNotContain(november.Rows, r => r.EmployeeId == leaver.Id);
        await ReadAsync<ItemRow>(await deputy.PostAsync($"/api/payroll/items/{incentive.Id}/settle", null));
        Assert.Equal(3600m, (await MonthAsync(deputy, "2026-11")).Rows.Single(r => r.EmployeeId == employee.Id).Net);

        // Settled, it's paid in November even to someone who doesn't work there any more.
        await ReadAsync<ItemRow>(await deputy.PostAsync($"/api/payroll/items/{owed.Id}/settle", null));
        var late = (await MonthAsync(deputy, "2026-11")).Rows.SingleOrDefault(r => r.EmployeeId == leaver.Id);
        Assert.NotNull(late);
        Assert.Equal((0, 400m, (string?)null), (late.PaidDays, late.Net, late.Problem));

        // Whoever worked the month and got no payslip stays on it, saying why.
        var without = closed.Rows.SingleOrDefault(r => r.EmployeeId == unpaid.Id);
        Assert.NotNull(without);
        Assert.Equal(("no_contract", (Guid?)null), (without.Problem, without.PayslipId));

        // The share is worked out from the contract, less the drawing on the closed payslip, and waits for the CEO.
        var managed = await ReadAsync<PayslipView>(await ceo.GetAsync(
            $"/api/payroll/payslips/{closed.Rows.Single(r => r.EmployeeId == manager.Id).PayslipId}"));
        Assert.Equal([(PayLineKind.Salary, 3000m), (PayLineKind.Drawing, 500m)], managed.Lines.Select(l => (l.Kind, l.Amount)));
        Assert.Equal(HttpStatusCode.BadRequest, (await Share(deputy, employee.Id, 20000)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Share(deputy, manager.Id, 5000 - 0.001m)).StatusCode);
        var share = await ReadAsync<ItemRow>(await Share(deputy, manager.Id, 20000), HttpStatusCode.Created);
        Assert.Equal((1500m, PayApproval.Pending, 2000m, 500m), (share.Amount, share.Approval, share.Calculation!.Share, share.Calculation.Drawn));
        Assert.Equal("share_taken", await CodeAsync(await Share(ceo, manager.Id, 20000)));
        Assert.Equal(3500m, (await MonthAsync(deputy, "2026-11")).Rows.Single(r => r.EmployeeId == manager.Id).Net);
        await ReadAsync<ItemRow>(await ceo.PostAsJsonAsync($"/api/payroll/items/{share.Id}/decide", new { approve = true }));
        Assert.Equal(5000m, (await MonthAsync(deputy, "2026-11")).Rows.Single(r => r.EmployeeId == manager.Id).Net);
        Assert.Equal("later_closed", await CodeAsync(await deputy.PostAsync("/api/payroll/months/2026-09/close", null)));

        // Nothing in a closed month changes.
        Assert.Equal("month_closed", await CodeAsync(await ItemAsync(ceo, employee.Id, "2026-10-01", "Overtime", 50)));
        Assert.Equal("month_closed", await CodeAsync(await ContractAsync(ceo, employee.Id, "2026-10-20", 4000)));
        Assert.Equal("month_closed", await CodeAsync(await deputy.PostAsJsonAsync($"/api/payroll/items/{overtime.Id}/dispute", new { note = "late" })));

        // The employee is told it's ready, without the amount, and sees their own payslip only.
        var told = await factory.WithServicesAsync(services => services.GetRequiredService<EverestDbContext>().Notifications
            .Where(n => n.UserId == staffId && n.Type == NotificationType.PayslipReady).ToListAsync());
        Assert.DoesNotContain(told.Single().Data.Values, v => v.Contains("1500"));
        var mine = await ReadAsync<List<PayslipSummary>>(await staff.GetAsync("/api/payroll/mine"));
        Assert.Equal(row.PayslipId, mine.Single().Id);
        var slip = await ReadAsync<PayslipView>(await staff.GetAsync($"/api/payroll/payslips/{row.PayslipId}"));
        Assert.Equal([PayLineKind.Salary], slip.Lines.Select(l => l.Kind));
        var colleague = await factory.NewUserAsync("Staff");
        Assert.Equal(HttpStatusCode.NotFound, (await colleague.GetAsync($"/api/payroll/payslips/{row.PayslipId}")).StatusCode);
        Assert.Empty(await ReadAsync<List<PayslipSummary>>(await colleague.GetAsync("/api/payroll/mine")));
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync("/api/payroll/months/2026-10")).StatusCode);

        // R09-02: after paying 900 from the safe, 600 is left.
        var obligations = await ReadAsync<ObligationsView>(await ceo.GetAsync($"/api/treasury/obligations?partyKind=Employee&partyId={staffId}"));
        var debt = obligations.Items.Single();
        Assert.Equal((ObligationDirection.OwedByUs, 1500m), (debt.Direction, debt.Amount));

        // R09-03: what a payslip owes is corrected in payroll, by an adjustment the CEO approves. The treasury doesn't cancel
        // it, or the payslip would go on showing as left what nobody owes any more.
        foreach (var supervisor in new[] { deputy, ceo })
        {
            var cancelled = await supervisor.PostAsJsonAsync($"/api/treasury/obligations/{debt.Id}/cancel", new { reason = "entered by mistake" });
            Assert.Equal((HttpStatusCode.Conflict, "payroll_debt"), (cancelled.StatusCode, await CodeAsync(cancelled)));
        }

        Assert.Equal((true, row.PayslipId), (debt.IsPayroll, debt.PayslipId));
        Assert.Equal(1500m, (await ReadAsync<PayslipView>(await deputy.GetAsync($"/api/payroll/payslips/{row.PayslipId}"))).Left);
        var safe = await SafeAsync(ceo, await IdOfAsync(ceo), 5000);
        await MoveAsync(ceo, "Payment", safe.Id, 900, ("settlesId", debt.Id));
        slip = await ReadAsync<PayslipView>(await deputy.GetAsync($"/api/payroll/payslips/{row.PayslipId}"));
        Assert.Equal((900m, 600m), (slip.Paid, slip.Left));

        // R09-03: a correction after closing is an adjustment linked to the payslip, which itself never changes.
        var adjustment = await ReadAsync<AdjustmentRow>(
            await deputy.PostAsJsonAsync($"/api/payroll/payslips/{row.PayslipId}/adjustments", new { amount = -100, reason = "a day was counted twice" }),
            HttpStatusCode.Created);
        Assert.Equal((PayApproval.Pending, (Guid?)null), (adjustment.Approval, adjustment.ObligationId));
        Assert.Equal(600m, (await ReadAsync<PayslipView>(await deputy.GetAsync($"/api/payroll/payslips/{row.PayslipId}"))).Left);
        adjustment = await ReadAsync<AdjustmentRow>(await ceo.PostAsJsonAsync($"/api/payroll/adjustments/{adjustment.Id}/decide", new { approve = true }));
        Assert.NotNull(adjustment.ObligationId);
        slip = await ReadAsync<PayslipView>(await deputy.GetAsync($"/api/payroll/payslips/{row.PayslipId}"));
        Assert.Equal((1500m, 500m), (slip.Net, slip.Left));
        var back = await ReadAsync<ObligationView>(await ceo.GetAsync($"/api/treasury/obligations/{adjustment.ObligationId}"));
        Assert.Equal((ObligationDirection.OwedToUs, 100m), (back.Obligation.Direction, back.Obligation.Amount));
        // The adjustment's own debt is payroll's too.
        Assert.Equal((true, row.PayslipId), (back.Obligation.IsPayroll, back.Obligation.PayslipId));
        Assert.Equal("payroll_debt", await CodeAsync(
            await deputy.PostAsJsonAsync($"/api/treasury/obligations/{adjustment.ObligationId}/cancel", new { reason = "entered by mistake" })));
    }

    [Fact]
    public async Task Contracts_and_items_check_their_rules_and_only_the_management_sees_pay()
    {
        var ceo = await factory.AdminAsync();
        var deputy = await DeputyAsync();
        var employee = await EmployeeAsync(ceo, "2026-01-01");

        Assert.Equal(HttpStatusCode.BadRequest, (await ContractAsync(ceo, employee.Id, "2026-12-01", 3000, delay: 16)).StatusCode);
        Assert.Equal("no_contract", await CodeAsync(await ItemAsync(ceo, employee.Id, "2026-12-01", "Overtime", 100)));
        var first = await ReadAsync<ContractRow>(await ContractAsync(ceo, employee.Id, "2026-12-01", 3000), HttpStatusCode.Created);
        Assert.Equal(PayApproval.Approved, first.Approval);
        // Only one approved version a day, and a new currency starts on the first of a month.
        Assert.Equal("duplicate", await CodeAsync(await ContractAsync(ceo, employee.Id, "2026-12-01", 3200)));
        Assert.Equal(HttpStatusCode.BadRequest, (await ContractAsync(ceo, employee.Id, "2027-01-15", 90000, "TRY")).StatusCode);
        // The profile shows the salary in force today: December hasn't started, so none yet.
        Assert.Null((await ReadAsync<EmployeeProfile>(await ceo.GetAsync($"/api/employees/{employee.Id}"))).MonthlySalary);

        // A refusal needs a reason.
        var raise = await ReadAsync<ContractRow>(await ContractAsync(deputy, employee.Id, "2027-02-01", 3300), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.PostAsJsonAsync($"/api/payroll/contracts/{raise.Id}/decide", new { approve = false })).StatusCode);
        var refused = await ReadAsync<ContractRow>(await ceo.PostAsJsonAsync($"/api/payroll/contracts/{raise.Id}/decide", new { approve = false, note = "not this year" }));
        Assert.Equal(PayApproval.Rejected, refused.Approval);
        var contracts = await ReadAsync<List<ContractRow>>(await deputy.GetAsync($"/api/payroll/employees/{employee.Id}/contracts"));
        Assert.Equal([raise.Id, first.Id], contracts.Select(c => c.Id));
        // The contracts page names whose they are from payroll, without the HR file.
        var header = await ReadAsync<PayrollEmployee>(await deputy.GetAsync($"/api/payroll/employees/{employee.Id}"));
        Assert.Equal(employee.FullName, header.FullName);
        Assert.Equal(HttpStatusCode.NotFound, (await deputy.GetAsync($"/api/payroll/employees/{Guid.NewGuid()}")).StatusCode);

        // R09-03: a contested item ends one of two ways: it's settled and counts, or the CEO refuses it. The deputy holds it
        // out and can't take it away.
        var bonus = await ReadAsync<ItemRow>(await ItemAsync(ceo, employee.Id, "2026-12-01", "Incentive", 300), HttpStatusCode.Created);
        var contested = await ReadAsync<ItemRow>(await deputy.PostAsJsonAsync($"/api/payroll/items/{bonus.Id}/dispute", new { note = "the target is contested" }));
        Assert.Equal((PayApproval.Approved, true, false), (contested.Approval, contested.Disputed, contested.CanRefuse));
        Assert.True((await MonthAsync(ceo, "2026-12")).Items.Single(i => i.Id == bonus.Id).CanRefuse);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await deputy.PostAsJsonAsync($"/api/payroll/items/{bonus.Id}/decide", new { approve = false, note = "not due" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.PostAsJsonAsync($"/api/payroll/items/{bonus.Id}/decide", new { approve = true })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.PostAsJsonAsync($"/api/payroll/items/{bonus.Id}/decide", new { approve = false })).StatusCode);
        var ended = await ReadAsync<ItemRow>(
            await ceo.PostAsJsonAsync($"/api/payroll/items/{bonus.Id}/decide", new { approve = false, note = "the target wasn't met" }));
        Assert.Equal((PayApproval.Rejected, false, false), (ended.Approval, ended.Disputed, ended.CanRefuse));
        // Refused, there's nothing left to contest or to settle.
        Assert.Equal(HttpStatusCode.BadRequest, (await deputy.PostAsJsonAsync($"/api/payroll/items/{bonus.Id}/dispute", new { note = "again" })).StatusCode);

        // Salaries are for the deputy and the CEO only: finance and staff see none of it.
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        Assert.Equal(HttpStatusCode.Forbidden, (await finance.GetAsync($"/api/payroll/employees/{employee.Id}/contracts")).StatusCode);
        var marketing = await factory.NewUserAsync("Staff", position: "Marketing");
        Assert.Equal(HttpStatusCode.Forbidden, (await marketing.GetAsync($"/api/payroll/employees/{employee.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await finance.GetAsync("/api/payroll/months/2026-12")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await deputy.GetAsync("/api/payroll/approvals")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.GetAsync("/api/payroll/months/2026-13")).StatusCode);
    }
}
