using System.Net;
using System.Net.Http.Json;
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
        Assert.Equal("no_contract", (await MonthAsync(deputy, "2026-10")).Rows.Single(r => r.EmployeeId == employee.Id).Problem);
        Assert.Equal(HttpStatusCode.Forbidden, (await deputy.PostAsJsonAsync($"/api/payroll/contracts/{contract.Id}/decide", new { approve = true })).StatusCode);
        var approvals = await ReadAsync<ApprovalsView>(await ceo.GetAsync("/api/payroll/approvals"));
        Assert.Contains(approvals.Contracts, c => c.Contract.Id == contract.Id);
        await ReadAsync<ContractRow>(await ceo.PostAsJsonAsync($"/api/payroll/contracts/{contract.Id}/decide", new { approve = true }));

        // R09-02: 3100 for a 31-day month, starting on the 17th, gives 1500 for 15 days.
        var row = (await MonthAsync(deputy, "2026-10")).Rows.Single(r => r.EmployeeId == employee.Id);
        Assert.Equal((31, 15, 1500m, (string?)null), (row.DaysInMonth, row.PaidDays, row.Net, row.Problem));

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

        // A month closes on its last day or after, in order.
        Assert.Equal("not_ended", await CodeAsync(await deputy.PostAsync("/api/payroll/months/2026-11/close", null)));
        var closed = await ReadAsync<MonthView>(await deputy.PostAsync("/api/payroll/months/2026-10/close", null));
        Assert.True(closed.Closed);
        row = closed.Rows.Single(r => r.EmployeeId == employee.Id);
        Assert.Equal((1500m, new DateOnly(2026, 11, 5), 0m), (row.Net, row.DueOn, row.Paid));
        Assert.Equal("closed", await CodeAsync(await deputy.PostAsync("/api/payroll/months/2026-10/close", null)));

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
        Assert.Equal("month_closed", await CodeAsync(await ceo.PostAsJsonAsync($"/api/payroll/items/{overtime.Id}/decide", new { approve = true })));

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
