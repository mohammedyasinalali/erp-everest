using System.Globalization;
using System.Security.Claims;
using Everest.Api.Audit;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Notifications;
using Everest.Domain.Common;
using Everest.Domain.Employees;
using Everest.Domain.Notifications;
using Everest.Domain.Payroll;
using Everest.Domain.Treasury;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Payroll;

/// <summary>
/// Payroll (owner spec R09-02, R09-03, R09-05): pay contracts in versions, the month's items, closing a month on its
/// actual days, and payslips that never change once closed. Salaries are for the deputy and the CEO; only the CEO
/// approves what has a financial effect; employees see their own payslips and nobody else's. Paying goes through the
/// treasury: every closed payslip opens what the company owes the employee, settled by allocations (R07-03).
/// </summary>
internal static class PayrollEndpoints
{
    public static void MapPayrollEndpoints(this IEndpointRouteBuilder api)
    {
        var payroll = api.MapGroup("/payroll").WithTags("Payroll").RequireAuthorization(Policies.Staff);
        var manage = Policies.For(Permissions.ManagePayroll);
        var approve = Policies.For(Permissions.ApprovePayroll);

        payroll.MapGet("/months/{month}", MonthAsync).RequireAuthorization(manage).AuditView("PayrollMonth", key: "month");
        payroll.MapPost("/months/{month}/close", CloseAsync).RequireAuthorization(manage);
        payroll.MapGet("/employees/{id:guid}", EmployeeAsync).RequireAuthorization(manage);
        payroll.MapGet("/employees/{id:guid}/contracts", ContractsAsync).RequireAuthorization(manage).AuditView("PayContract");
        payroll.MapPost("/employees/{id:guid}/contracts", AddContractAsync).RequireAuthorization(manage);
        payroll.MapPost("/contracts/{id:guid}/decide", DecideContractAsync).RequireAuthorization(approve);
        payroll.MapPost("/items", AddItemAsync).RequireAuthorization(manage);
        payroll.MapPost("/items/{id:guid}/decide", DecideItemAsync).RequireAuthorization(approve);
        payroll.MapPost("/items/{id:guid}/dispute", DisputeAsync).RequireAuthorization(manage);
        payroll.MapPost("/items/{id:guid}/settle", SettleAsync).RequireAuthorization(manage);
        payroll.MapGet("/payslips/{id:guid}", PayslipAsync).AuditView("Payslip");
        payroll.MapPost("/payslips/{id:guid}/adjustments", AdjustAsync).RequireAuthorization(manage);
        payroll.MapPost("/adjustments/{id:guid}/decide", DecideAdjustmentAsync).RequireAuthorization(approve);
        payroll.MapGet("/approvals", ApprovalsAsync).RequireAuthorization(approve);
        payroll.MapGet("/mine", MineAsync);
    }

    private static DateOnly? ParseMonth(string month) =>
        DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var m) ? m : null;

    private static DateOnly End(DateOnly month) => month.AddMonths(1).AddDays(-1);

    // ── The month ────────────────────────────────────────────────────────────

    private static async Task<Results<Ok<MonthView>, ValidationProblem>> MonthAsync(
        string month, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        if (ParseMonth(month) is not { } m)
        {
            return Problems.Validation("month", "Give the month as yyyy-MM.");
        }

        return TypedResults.Ok(await ViewAsync(db, http.User, clock, m));
    }

    private static async Task<MonthView> ViewAsync(EverestDbContext db, ClaimsPrincipal user, CompanyClock clock, DateOnly m)
    {
        var closed = await db.PayrollMonths.AsNoTracking().SingleOrDefaultAsync(p => p.Month == m);
        var employees = await EmployeesInAsync(db, m);
        var items = await db.PayItems.AsNoTracking().Where(i => i.Month == m).OrderBy(i => i.Kind).ToListAsync();
        List<PayRow> rows;
        string? cannotClose = null;
        if (closed is not null)
        {
            var slips = await db.Payslips.AsNoTracking().Where(p => p.Month == m).ToListAsync();
            var paid = await PaidAsync(db, slips);
            var names = await db.Employees.AsNoTracking().Where(e => slips.Select(s => s.EmployeeId).Contains(e.Id))
                .ToDictionaryAsync(e => e.Id);
            // Whoever worked the month and got no payslip stays on it, so nobody is left out of a closed month without a word.
            var days = DateTime.DaysInMonth(m.Year, m.Month);
            rows = slips.Select(s => new PayRow(s.EmployeeId, names[s.EmployeeId].FullName, names[s.EmployeeId].Department, s.Currency,
                    s.DaysInMonth, s.PaidDays, s.Gross, s.Deductions, s.Net, s.Id, s.DueOn, paid.GetValueOrDefault(s.Id), null))
                .Concat(employees.Where(e => !names.ContainsKey(e.Id))
                    .Select(e => new PayRow(e.Id, e.FullName, e.Department, null, days, 0, 0, 0, 0, null, null, null, "no_contract")))
                .OrderBy(r => r.Employee).ToList();
        }
        else
        {
            rows = [];
            var drafts = await DraftsAsync(db, m, employees, items);
            foreach (var (employee, draft, problem, waiting) in drafts)
            {
                rows.Add(new PayRow(employee.Id, employee.FullName, employee.Department, draft?.Currency,
                    draft?.DaysInMonth ?? DateTime.DaysInMonth(m.Year, m.Month), draft?.PaidDays ?? 0, draft?.Gross ?? 0, draft?.Deductions ?? 0,
                    draft?.Net ?? 0, null, null, null, problem, waiting));
            }

            cannotClose = await CannotCloseAsync(db, m, clock.Today) ?? Undecided(drafts, items);
        }

        var lastClosed = await db.PayrollMonths.AsNoTracking().MaxAsync(p => (DateOnly?)p.Month);
        return new MonthView(
            m, clock.Today, closed is not null, closed?.ClosedAt,
            closed is null ? null : await db.Users.Where(u => u.Id == closed.ClosedById).Select(u => u.FullName).SingleOrDefaultAsync(),
            cannotClose, lastClosed, rows, await ItemRowsAsync(db, user, items));
    }

    /// <summary>
    /// Everyone employed for at least a day of the month, and whoever has something coming in it after they left: an item
    /// that counts, such as a contested incentive carried here and settled since.
    /// </summary>
    private static Task<List<Employee>> EmployeesInAsync(EverestDbContext db, DateOnly month)
    {
        var end = End(month);
        return db.Employees.AsNoTracking()
            .Where(e => (e.HiredOn <= end && (e.LeftOn == null || e.LeftOn >= month))
                || db.PayItems.Any(i => i.EmployeeId == e.Id && i.Month == month && i.Approval == PayApproval.Approved && !i.Disputed))
            .OrderBy(e => e.FullName).ToListAsync();
    }

    /// <summary>
    /// Each employee's month from approved contracts only, and whether a version that would pay days of it still waits for
    /// approval.
    /// </summary>
    private static async Task<List<(Employee Employee, PayDraft? Draft, string? Problem, bool Waiting)>> DraftsAsync(
        EverestDbContext db, DateOnly month, List<Employee> employees, List<PayItem> items)
    {
        var ids = employees.Select(e => e.Id).ToList();
        var end = End(month);
        var versions = await db.PayContracts.AsNoTracking()
            .Where(c => ids.Contains(c.EmployeeId) && c.Approval != PayApproval.Rejected && c.EffectiveFrom <= end).ToListAsync();
        var contracts = versions.Where(c => c.Approval == PayApproval.Approved).ToList();
        var waiting = versions.Where(c => c.Approval == PayApproval.Pending).Select(c => c.EmployeeId).ToHashSet();
        // No financial effect without approval (R09-01): only approved unpaid leave takes days off.
        var leave = await db.LeaveRequests.AsNoTracking()
            .Where(l => ids.Contains(l.EmployeeId) && l.Type == LeaveType.Unpaid && l.Status == LeaveStatus.Approved && l.StartsOn <= end && l.EndsOn >= month)
            .Select(l => new { l.EmployeeId, l.StartsOn, l.EndsOn })
            .ToListAsync();
        var result = new List<(Employee, PayDraft?, string?, bool)>();
        foreach (var e in employees)
        {
            try
            {
                var draft = PayCalculator.Draft(month, e.HiredOn, e.LeftOn, contracts.Where(c => c.EmployeeId == e.Id),
                    leave.Where(l => l.EmployeeId == e.Id).Select(l => (l.StartsOn, l.EndsOn)), items.Where(i => i.EmployeeId == e.Id));
                result.Add((e, draft, draft is null ? "no_contract" : null, waiting.Contains(e.Id)));
            }
            catch (DomainException)
            {
                result.Add((e, null, "currency", waiting.Contains(e.Id)));
            }
        }

        return result;
    }

    /// <summary>
    /// What in the month still waits for a decision, if anything (R09-02): a contract version or an item nobody approved or
    /// refused yet. Nothing in a closed month can be approved, so closing over one would leave it unpaid for good, and the
    /// employee without a word. A contested item isn't in the way: it moves on when the month closes.
    /// </summary>
    private static string? Undecided(List<(Employee Employee, PayDraft? Draft, string? Problem, bool Waiting)> drafts, List<PayItem> items) =>
        drafts.Any(d => d.Waiting) ? "contract_pending" : items.Any(Waits) ? "items_pending" : null;

    private static bool Waits(PayItem item) => item.Approval == PayApproval.Pending && !item.Disputed;

    /// <summary>Why the month can't be closed yet, if it can't: it hasn't ended, or the month before is still open.</summary>
    private static async Task<string?> CannotCloseAsync(EverestDbContext db, DateOnly month, DateOnly today)
    {
        if (today < End(month))
        {
            return "not_ended";
        }

        var last = await db.PayrollMonths.MaxAsync(p => (DateOnly?)p.Month);
        return last switch
        {
            null => null,
            { } l when l > month => "later_closed",
            { } l when l < month.AddMonths(-1) => "previous_open",
            _ => null,
        };
    }

    /// <summary>
    /// Closes the month on its actual days (R09-02): every employee's payslip is fixed, what was approved and not contested
    /// goes into it, and each one opens what the company owes the employee, due the contract's days after the month.
    /// It doesn't close over a contract version or an item that still waits for approval, and what's contested moves into
    /// the next month: nothing undecided is left in a month that can't change any more.
    /// </summary>
    private static async Task<Results<Ok<MonthView>, ValidationProblem, ProblemHttpResult>> CloseAsync(
        string month, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        if (ParseMonth(month) is not { } m)
        {
            return Problems.Validation("month", "Give the month as yyyy-MM.");
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlAsync($"LOCK TABLE payroll_months IN EXCLUSIVE MODE");
        if (await db.PayrollMonths.AnyAsync(p => p.Month == m))
        {
            return Problems.Conflict("closed", "That month is already closed.");
        }

        if (await CannotCloseAsync(db, m, clock.Today) is { } why)
        {
            return Problems.Conflict(why, why switch
            {
                "not_ended" => "A month closes on its last day or after.",
                "previous_open" => "Close the month before first.",
                _ => "A later month is already closed.",
            });
        }

        var employees = await EmployeesInAsync(db, m);
        var items = await db.PayItems.Where(i => i.Month == m).ToListAsync();
        var drafts = await DraftsAsync(db, m, employees, items);
        if (Undecided(drafts, items) is { } undecided)
        {
            var theirs = items.Where(Waits).Select(i => i.EmployeeId).ToList();
            var who = undecided == "contract_pending"
                ? drafts.Where(d => d.Waiting).Select(d => d.Employee.FullName).ToList()
                : await db.Employees.AsNoTracking().Where(e => theirs.Contains(e.Id)).OrderBy(e => e.FullName).Select(e => e.FullName).ToListAsync();
            return Problems.Conflict(undecided,
                $"{string.Join(", ", who)}: {(undecided == "contract_pending" ? "a contract version" : "an item")} still waits for approval. "
                + "Nothing in a closed month can be approved, so it's approved or refused first.",
                new Dictionary<string, object?> { ["employees"] = who });
        }

        if (drafts.FirstOrDefault(d => d.Problem == "currency") is { Employee: { } mixed })
        {
            return Problems.Conflict("currency", $"{mixed.FullName}'s month mixes currencies.");
        }

        var me = http.User.UserId();
        var centres = await CentresAsync(db);
        db.PayrollMonths.Add(new PayrollMonth(m, clock.Today, me, clock.Now));
        var ready = new List<Payslip>();
        foreach (var (employee, draft, _, _) in drafts)
        {
            if (draft is null)
            {
                continue;
            }

            var payslip = new Payslip(employee.Id, m, draft, items.Where(i => i.EmployeeId == employee.Id), me);
            db.Payslips.Add(payslip);
            if (OwedFor(employee, draft.Net, draft.Currency, End(m), payslip.DueOn, $"Payroll {m:yyyy-MM}", me, centres) is { } owed)
            {
                db.Obligations.Add(owed);
                payslip.LinkObligation(owed.Id);
            }

            ready.Add(payslip);
        }

        // R09-03: what's contested was never paid, and it isn't left behind in a month nothing can change any more. It moves
        // into the next one, still contested, to be settled or refused there.
        foreach (var contested in items.Where(i => i.Disputed && i.Approval != PayApproval.Rejected))
        {
            contested.CarryTo(m.AddMonths(1));
        }

        await db.SaveChangesAsync();
        await tx.CommitAsync();

        // Only that it's ready: the amount stays on the payslip.
        foreach (var payslip in ready)
        {
            await notifier.ToEmployeeAsync(payslip.EmployeeId, NotificationType.PayslipReady,
                new Dictionary<string, string> { ["month"] = m.ToString("yyyy-MM", CultureInfo.InvariantCulture) }, $"/payroll/payslips/{payslip.Id}");
        }

        return TypedResults.Ok(await ViewAsync(db, http.User, clock, m));
    }

    /// <summary>
    /// What a payslip or an adjustment leaves owing: to the employee when positive, from them when negative. Linked to their
    /// login when they have one, so it offsets against their advances (R07-04).
    /// </summary>
    /// <remarks>
    /// Pay owed to an employee is fixed spending of their department's cost centre (R08-02). It isn't held to the budget:
    /// the CEO already approved the pay itself, so a month always closes; it shows in the budget as committed.
    /// </remarks>
    private static Obligation? OwedFor(
        Employee employee, decimal net, Currency currency, DateOnly on, DateOnly? due, string reason, Guid by,
        IReadOnlyDictionary<Department, Guid> centres)
    {
        if (net == 0)
        {
            return null;
        }

        var owed = new Obligation(
            ObligationKind.Debt, net > 0 ? ObligationDirection.OwedByUs : ObligationDirection.OwedToUs,
            employee.UserId is null ? PartyKind.Other : PartyKind.Employee, employee.UserId, employee.FullName, Math.Abs(net), currency, on,
            due is { } d && d >= on ? d : null, reason, by);
        if (net > 0 && centres.TryGetValue(employee.Department, out var centre))
        {
            owed.BookTo(centre, SpendingClass.Fixed, null);
        }

        return owed;
    }

    /// <summary>Each department's active cost centre (the first by code, if there are several).</summary>
    private static async Task<Dictionary<Department, Guid>> CentresAsync(EverestDbContext db) =>
        (await db.CostCentres.AsNoTracking().Where(c => c.IsActive && c.Department != null).OrderBy(c => c.Code).ToListAsync())
        .GroupBy(c => c.Department!.Value)
        .ToDictionary(g => g.Key, g => g.First().Id);

    private static async Task<Dictionary<Guid, decimal>> PaidAsync(EverestDbContext db, List<Payslip> slips)
    {
        var ids = slips.Select(s => s.ObligationId).OfType<Guid>().ToList();
        var settled = await db.Obligations.AsNoTracking().Where(o => ids.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Settled);
        return slips.ToDictionary(s => s.Id, s => s.ObligationId is { } o ? settled.GetValueOrDefault(o) : 0);
    }

    // ── Contracts ────────────────────────────────────────────────────────────

    private static async Task<Results<Ok<PayrollEmployee>, NotFound>> EmployeeAsync(Guid id, EverestDbContext db) =>
        await db.Employees.AsNoTracking().Where(e => e.Id == id)
            .Select(e => new PayrollEmployee(e.Id, e.FullName, e.JobTitle, e.Department, e.HiredOn))
            .SingleOrDefaultAsync() is { } employee
            ? TypedResults.Ok(employee)
            : TypedResults.NotFound();

    private static async Task<Results<Ok<List<ContractRow>>, NotFound>> ContractsAsync(
        Guid id, HttpContext http, EverestDbContext db)
    {
        if (!await db.Employees.AnyAsync(e => e.Id == id))
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(await ContractRowsAsync(db, http.User, db.PayContracts.AsNoTracking().Where(c => c.EmployeeId == id)));
    }

    private static async Task<List<ContractRow>> ContractRowsAsync(
        EverestDbContext db, ClaimsPrincipal user, IQueryable<PayContract> query)
    {
        var may = await MayDecideAsync(db, user);
        var list = await query.OrderByDescending(c => c.EffectiveFrom).ThenByDescending(c => c.CreatedAt).ToListAsync();
        var users = await UsersAsync(db, list.SelectMany(c => new[] { c.CreatedById, c.DecidedById ?? Guid.Empty }));
        return list.Select(c => new ContractRow(c.Id, c.EffectiveFrom, c.MonthlyAmount, c.Currency, c.PayDelayDays, c.Note, c.Approval,
            users.GetValueOrDefault(c.CreatedById), c.DecidedById is { } d ? users.GetValueOrDefault(d) : null, c.DecidedAt, c.DecisionNote,
            c.Approval == PayApproval.Pending && may(c.CreatedById, c.EmployeeId), c.MonthlyDrawing, c.SharePercent, c.ShareBasis,
            c.Guarantee)).ToList();
    }

    private static async Task<Dictionary<Guid, string>> UsersAsync(EverestDbContext db, IEnumerable<Guid> ids)
    {
        var list = ids.Distinct().ToList();
        return await db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
    }

    private static async Task<Results<Created<ContractRow>, NotFound, ValidationProblem, ProblemHttpResult>> AddContractAsync(
        Guid id, SaveContractRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var employee = await db.Employees.SingleOrDefaultAsync(e => e.Id == id);
        if (employee is null)
        {
            return TypedResults.NotFound();
        }

        if (await ClosedProblemAsync(db, request.EffectiveFrom) is { } closed)
        {
            return closed;
        }

        // A month is paid in one currency: a new currency starts on the first of a month.
        var before = await db.PayContracts.AsNoTracking()
            .Where(c => c.EmployeeId == id && c.Approval == PayApproval.Approved && c.EffectiveFrom < request.EffectiveFrom)
            .OrderByDescending(c => c.EffectiveFrom).FirstOrDefaultAsync();
        if (before is not null && before.Currency != request.Currency && request.EffectiveFrom.Day != 1)
        {
            return Problems.Validation("effectiveFrom", "A change of currency starts on the first of a month.");
        }

        PayContract contract;
        try
        {
            contract = new PayContract(id, request.EffectiveFrom, request.MonthlyAmount, request.Currency, request.PayDelayDays, request.Note,
                http.User.UserId(), request.MonthlyDrawing, request.SharePercent, request.ShareBasis, request.Guarantee);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("contract", ex);
        }

        db.PayContracts.Add(contract);
        if (http.User.ApprovesOwn(Permissions.ApprovePayroll))
        {
            if (await ApproveContractAsync(db, contract, employee, http.User.UserId(), clock) is { } duplicate)
            {
                return duplicate;
            }
        }

        await db.SaveChangesAsync();
        if (contract.Approval == PayApproval.Pending)
        {
            await AskCeoAsync(notifier, "contract", employee.FullName, http.User.UserId());
        }

        return TypedResults.Created($"/api/payroll/contracts/{contract.Id}",
            (await ContractRowsAsync(db, http.User, db.PayContracts.AsNoTracking().Where(c => c.Id == contract.Id))).Single());
    }

    /// <summary>A day already in a closed month can't be touched.</summary>
    private static async Task<ProblemHttpResult?> ClosedProblemAsync(EverestDbContext db, DateOnly day)
    {
        var last = await db.PayrollMonths.MaxAsync(p => (DateOnly?)p.Month);
        return last is { } l && day <= End(l)
            ? Problems.Conflict("month_closed", $"Payroll is closed through {End(l):yyyy-MM-dd}: correct it with an adjustment.")
            : null;
    }

    private static async Task<ProblemHttpResult?> ApproveContractAsync(
        EverestDbContext db, PayContract contract, Employee employee, Guid by, CompanyClock clock, string? note = null)
    {
        if (await db.PayContracts.AnyAsync(c => c.EmployeeId == contract.EmployeeId && c.Id != contract.Id && c.Approval == PayApproval.Approved
                && c.EffectiveFrom == contract.EffectiveFrom))
        {
            return Problems.Conflict("duplicate", "Another approved version starts that day.");
        }

        contract.Decide(true, by, clock.Now, note);
        // The profile shows the salary in force today.
        var inForce = await db.PayContracts.AsNoTracking()
            .Where(c => c.EmployeeId == contract.EmployeeId && c.Approval == PayApproval.Approved && c.EffectiveFrom <= clock.Today)
            .OrderByDescending(c => c.EffectiveFrom).FirstOrDefaultAsync();
        var current = contract.EffectiveFrom <= clock.Today && (inForce is null || contract.EffectiveFrom >= inForce.EffectiveFrom) ? contract : inForce;
        if (current is not null)
        {
            employee.SetSalary(new Money(current.MonthlyAmount, current.Currency));
        }

        return null;
    }

    private static ProblemHttpResult OwnRequest =>
        Problems.Forbidden("own_request", "Someone else decides on what you entered or on your own pay.");

    /// <summary>Whether the user may approve an entry, by who made it and whose pay it is.</summary>
    private static async Task<Func<Guid, Guid, bool>> MayDecideAsync(EverestDbContext db, ClaimsPrincipal user)
    {
        var me = user.UserId();
        var mine = await db.Employees.Where(e => e.UserId == me).Select(e => (Guid?)e.Id).FirstOrDefaultAsync();
        return (createdById, employeeId) => user.MayDecide(Permissions.ApprovePayroll, createdById, employeeId == mine ? me : null);
    }

    private static Task AskCeoAsync(Notifier notifier, string what, string employee, Guid except) =>
        notifier.ToHoldersAsync(Permissions.ApprovePayroll, NotificationType.PayrollApprovalNeeded,
            new Dictionary<string, string> { ["what"] = what, ["employee"] = employee }, "/payroll", except: except);

    private static async Task<Results<Ok<ContractRow>, NotFound, ValidationProblem, ProblemHttpResult>> DecideContractAsync(
        Guid id, DecideRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var contract = await db.PayContracts.SingleOrDefaultAsync(c => c.Id == id);
        if (contract is null)
        {
            return TypedResults.NotFound();
        }

        if (!(await MayDecideAsync(db, http.User))(contract.CreatedById, contract.EmployeeId))
        {
            return OwnRequest;
        }

        if (request.Approve && await ClosedProblemAsync(db, contract.EffectiveFrom) is { } closed)
        {
            return closed;
        }

        try
        {
            if (request.Approve)
            {
                var employee = await db.Employees.SingleAsync(e => e.Id == contract.EmployeeId);
                if (await ApproveContractAsync(db, contract, employee, http.User.UserId(), clock, request.Note) is { } duplicate)
                {
                    return duplicate;
                }
            }
            else
            {
                contract.Decide(false, http.User.UserId(), clock.Now, request.Note);
            }
        }
        catch (DomainException ex)
        {
            return Problems.Validation("decision", ex);
        }

        await db.SaveChangesAsync();
        return TypedResults.Ok((await ContractRowsAsync(db, http.User, db.PayContracts.AsNoTracking().Where(c => c.Id == id))).Single());
    }

    // ── Items ────────────────────────────────────────────────────────────────

    private static async Task<List<ItemRow>> ItemRowsAsync(EverestDbContext db, ClaimsPrincipal user, List<PayItem> items)
    {
        var may = await MayDecideAsync(db, user);
        var employees = await db.Employees.AsNoTracking().Where(e => items.Select(i => i.EmployeeId).Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, e => e.FullName);
        var users = await UsersAsync(db, items.Select(i => i.CreatedById));
        return items.Select(i => new ItemRow(i.Id, i.EmployeeId, employees.GetValueOrDefault(i.EmployeeId) ?? "", i.Month, i.Kind, i.Amount, i.Currency,
            i.Note, i.Approval, i.Disputed, i.DisputeNote, users.GetValueOrDefault(i.CreatedById), i.DecisionNote, i.PayslipId,
            i.Approval == PayApproval.Pending && may(i.CreatedById, i.EmployeeId), i.Calculation,
            i.Approval == PayApproval.Approved && i.Disputed && i.PayslipId is null && may(i.CreatedById, i.EmployeeId))).ToList();
    }

    private static async Task<Results<Created<ItemRow>, NotFound, ValidationProblem, ProblemHttpResult>> AddItemAsync(
        SaveItemRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var employee = await db.Employees.AsNoTracking().SingleOrDefaultAsync(e => e.Id == request.EmployeeId);
        if (employee is null)
        {
            return TypedResults.NotFound();
        }

        var month = new DateOnly(request.Month.Year, request.Month.Month, 1);
        if (await db.PayrollMonths.AnyAsync(p => p.Month == month))
        {
            return Problems.Conflict("month_closed", "That month is closed: correct it with an adjustment.");
        }

        // In the currency the month is paid in.
        var contract = await db.PayContracts.AsNoTracking()
            .Where(c => c.EmployeeId == employee.Id && c.Approval == PayApproval.Approved && c.EffectiveFrom <= End(month))
            .OrderByDescending(c => c.EffectiveFrom).FirstOrDefaultAsync();
        if (contract is null)
        {
            return Problems.Conflict("no_contract", "There's no approved contract for that month.");
        }

        PayItem item;
        try
        {
            if (request.Kind == PayItemKind.Share)
            {
                var (share, problem) = await ShareAsync(db, employee.Id, month, request, contract.Currency, http.User.UserId());
                if (problem is not null)
                {
                    return problem;
                }

                item = share!;
            }
            else
            {
                item = new PayItem(employee.Id, month, request.Kind, request.Amount, contract.Currency, request.Note, http.User.UserId());
            }

            if (http.User.ApprovesOwn(Permissions.ApprovePayroll))
            {
                item.Decide(true, http.User.UserId(), clock.Now, null);
            }
        }
        catch (DomainException ex)
        {
            return Problems.Validation("item", ex);
        }

        db.PayItems.Add(item);
        await db.SaveChangesAsync();
        if (item.Approval == PayApproval.Pending)
        {
            await AskCeoAsync(notifier, "item", employee.FullName, http.User.UserId());
        }

        return TypedResults.Created($"/api/payroll/items/{item.Id}", (await ItemRowsAsync(db, http.User, [item])).Single());
    }

    /// <summary>
    /// The contract's share of a period's profit (R09-03): by the approved version in force at its end, less the drawings on
    /// its closed payslips. Each month's profit is shared once.
    /// </summary>
    private static async Task<(PayItem? Item, ProblemHttpResult? Problem)> ShareAsync(
        EverestDbContext db, Guid employeeId, DateOnly month, SaveItemRequest request, Currency currency, Guid by)
    {
        if (request.Profit is not { } profit)
        {
            throw new DomainException("Give the profit the share is of.", "profit");
        }

        if (request.ShareFrom is not { } start || request.ShareTo is not { } finish)
        {
            throw new DomainException("Give the first and the last month.", "shareFrom");
        }

        var from = new DateOnly(start.Year, start.Month, 1);
        var to = new DateOnly(finish.Year, finish.Month, 1);
        if (await db.PayrollMonths.MaxAsync(p => (DateOnly?)p.Month) is not { } last || last < to)
        {
            return (null, Problems.Conflict("share_open", "Close the payroll of the period's months first: the drawings come from their payslips."));
        }

        var contract = await db.PayContracts.AsNoTracking()
            .Where(c => c.EmployeeId == employeeId && c.Approval == PayApproval.Approved && c.EffectiveFrom <= End(to))
            .OrderByDescending(c => c.EffectiveFrom).FirstOrDefaultAsync();
        if (contract?.SharePercent is null)
        {
            throw new DomainException("There's no approved contract with a share for that period.", "employeeId");
        }

        if (contract.Currency != currency)
        {
            throw new DomainException("The contract's currency changed since: the share is paid by an adjustment.", "shareTo");
        }

        var shared = await db.PayItems.AsNoTracking()
            .Where(i => i.EmployeeId == employeeId && i.Kind == PayItemKind.Share && i.Approval != PayApproval.Rejected).ToListAsync();
        if (shared.Any(i => i.Calculation is { } c && c.From <= to && c.To >= from))
        {
            return (null, Problems.Conflict("share_taken", "A share was already worked out for some of these months."));
        }

        var drawn = (await db.Payslips.AsNoTracking().Where(p => p.EmployeeId == employeeId && p.Month >= from && p.Month <= to).ToListAsync())
            .Where(p => p.Currency == currency)
            .Sum(p => p.Lines.Where(l => l.Kind == PayLineKind.Drawing).Sum(l => l.Amount));
        return (PayItem.ShareOf(contract, month, contract.ShareOf(profit, from, to, drawn), request.Note, by), null);
    }

    private static async Task<Results<Ok<ItemRow>, NotFound, ValidationProblem, ProblemHttpResult>> DecideItemAsync(
        Guid id, DecideRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var may = await MayDecideAsync(db, http.User);
        return await db.PayItems.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id) is { } item && !may(item.CreatedById, item.EmployeeId)
            ? OwnRequest
            : await OnItemAsync(id, http, db, i => i.Decide(request.Approve, http.User.UserId(), clock.Now, request.Note));
    }

    /// <summary>Holds an item out of the month while it's contested: a disputed incentive is never carried (R09-03).</summary>
    private static Task<Results<Ok<ItemRow>, NotFound, ValidationProblem, ProblemHttpResult>> DisputeAsync(
        Guid id, NoteRequest request, HttpContext http, EverestDbContext db) =>
        OnItemAsync(id, http, db, i => i.Dispute(request.Note));

    private static Task<Results<Ok<ItemRow>, NotFound, ValidationProblem, ProblemHttpResult>> SettleAsync(
        Guid id, HttpContext http, EverestDbContext db) =>
        OnItemAsync(id, http, db, i => i.SettleDispute());

    private static async Task<Results<Ok<ItemRow>, NotFound, ValidationProblem, ProblemHttpResult>> OnItemAsync(
        Guid id, HttpContext http, EverestDbContext db, Action<PayItem> change)
    {
        var item = await db.PayItems.SingleOrDefaultAsync(i => i.Id == id);
        if (item is null)
        {
            return TypedResults.NotFound();
        }

        if (await db.PayrollMonths.AnyAsync(p => p.Month == item.Month))
        {
            return Problems.Conflict("month_closed", "That month is closed: correct it with an adjustment.");
        }

        try
        {
            change(item);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("item", ex);
        }

        await db.SaveChangesAsync();
        return TypedResults.Ok((await ItemRowsAsync(db, http.User, [item])).Single());
    }

    // ── Payslips and adjustments ─────────────────────────────────────────────

    /// <summary>A payslip: the deputy and the CEO, or the employee it belongs to. Nobody sees a colleague's (R09-03).</summary>
    private static async Task<Results<Ok<PayslipView>, NotFound>> PayslipAsync(Guid id, HttpContext http, EverestDbContext db)
    {
        var payslip = await db.Payslips.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id);
        var employee = payslip is null ? null : await db.Employees.AsNoTracking().SingleAsync(e => e.Id == payslip.EmployeeId);
        if (payslip is null || employee is null || (!http.User.Can(Permissions.ManagePayroll) && employee.UserId != http.User.UserId()))
        {
            return TypedResults.NotFound();
        }

        var adjustments = await AdjustmentRowsAsync(db, http.User, db.PayAdjustments.AsNoTracking().Where(a => a.PayslipId == id));
        var approved = adjustments.Where(a => a.Approval == PayApproval.Approved).ToList();
        var paid = (await PaidAsync(db, [payslip]))[payslip.Id];
        // What's left: the payslip's own balance, plus or minus whatever approved adjustments still leave open.
        var owed = Math.Abs(payslip.Net) - paid;
        var left = (payslip.Net >= 0 ? owed : -owed) + approved.Sum(a => a.Amount >= 0 ? a.Amount - (a.Settled ?? 0) : a.Amount + (a.Settled ?? 0));
        return TypedResults.Ok(new PayslipView(payslip.Id, employee.Id, employee.FullName, employee.JobTitle, employee.Department, payslip.Month,
            payslip.Currency, payslip.DaysInMonth, payslip.PaidDays, payslip.Lines, payslip.Gross, payslip.Deductions, payslip.Net, payslip.DueOn,
            paid, left, adjustments));
    }

    private static async Task<List<AdjustmentRow>> AdjustmentRowsAsync(
        EverestDbContext db, ClaimsPrincipal user, IQueryable<PayAdjustment> query)
    {
        var may = await MayDecideAsync(db, user);
        var list = await query.OrderBy(a => a.CreatedAt).ToListAsync();
        var slips = await db.Payslips.AsNoTracking().Where(p => list.Select(a => a.PayslipId).Contains(p.Id))
            .Select(p => new { p.Id, p.Month, p.EmployeeId }).ToDictionaryAsync(p => p.Id);
        var employees = await db.Employees.AsNoTracking().Where(e => slips.Values.Select(s => s.EmployeeId).Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, e => e.FullName);
        var users = await UsersAsync(db, list.Select(a => a.CreatedById));
        var obligations = list.Select(a => a.ObligationId).OfType<Guid>().ToList();
        var settled = await db.Obligations.AsNoTracking().Where(o => obligations.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Settled);
        return list.Select(a => new AdjustmentRow(a.Id, a.PayslipId, employees.GetValueOrDefault(slips[a.PayslipId].EmployeeId) ?? "",
            slips[a.PayslipId].Month, a.Amount, a.Currency, a.Reason, a.Approval, users.GetValueOrDefault(a.CreatedById), a.DecisionNote,
            a.ObligationId, a.ObligationId is { } o ? settled.GetValueOrDefault(o) : null,
            a.Approval == PayApproval.Pending && may(a.CreatedById, slips[a.PayslipId].EmployeeId))).ToList();
    }

    /// <summary>
    /// Corrects a closed payslip without changing it (R09-03): the adjustment is linked to it and, once approved, opens its
    /// own obligation: owed to the employee when positive, by them when negative.
    /// </summary>
    private static async Task<Results<Created<AdjustmentRow>, NotFound, ValidationProblem>> AdjustAsync(
        Guid id, AdjustRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var payslip = await db.Payslips.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id);
        if (payslip is null)
        {
            return TypedResults.NotFound();
        }

        var employee = await db.Employees.AsNoTracking().SingleAsync(e => e.Id == payslip.EmployeeId);
        PayAdjustment adjustment;
        try
        {
            adjustment = new PayAdjustment(payslip, request.Amount, request.Reason, http.User.UserId());
        }
        catch (DomainException ex)
        {
            return Problems.Validation("adjustment", ex);
        }

        db.PayAdjustments.Add(adjustment);
        if (http.User.ApprovesOwn(Permissions.ApprovePayroll))
        {
            adjustment.Decide(true, http.User.UserId(), clock.Now, null);
            Open(db, adjustment, employee, payslip, http.User.UserId(), clock, await CentresAsync(db));
        }

        await db.SaveChangesAsync();
        if (adjustment.Approval == PayApproval.Pending)
        {
            await AskCeoAsync(notifier, "adjustment", employee.FullName, http.User.UserId());
        }

        return TypedResults.Created($"/api/payroll/adjustments/{adjustment.Id}",
            (await AdjustmentRowsAsync(db, http.User, db.PayAdjustments.AsNoTracking().Where(a => a.Id == adjustment.Id))).Single());
    }

    private static void Open(
        EverestDbContext db, PayAdjustment adjustment, Employee employee, Payslip payslip, Guid by, CompanyClock clock,
        IReadOnlyDictionary<Department, Guid> centres)
    {
        var owed = OwedFor(employee, adjustment.Amount, adjustment.Currency, clock.Today, null,
            $"Payroll {payslip.Month:yyyy-MM} adjustment", by, centres)!;
        db.Obligations.Add(owed);
        adjustment.LinkObligation(owed.Id);
    }

    private static async Task<Results<Ok<AdjustmentRow>, NotFound, ValidationProblem, ProblemHttpResult>> DecideAdjustmentAsync(
        Guid id, DecideRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var adjustment = await db.PayAdjustments.SingleOrDefaultAsync(a => a.Id == id);
        if (adjustment is null)
        {
            return TypedResults.NotFound();
        }

        var paidTo = await db.Payslips.Where(p => p.Id == adjustment.PayslipId).Select(p => p.EmployeeId).SingleAsync();
        if (!(await MayDecideAsync(db, http.User))(adjustment.CreatedById, paidTo))
        {
            return OwnRequest;
        }

        try
        {
            adjustment.Decide(request.Approve, http.User.UserId(), clock.Now, request.Note);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("decision", ex);
        }

        if (adjustment.Approval == PayApproval.Approved)
        {
            var payslip = await db.Payslips.AsNoTracking().SingleAsync(p => p.Id == adjustment.PayslipId);
            var employee = await db.Employees.AsNoTracking().SingleAsync(e => e.Id == payslip.EmployeeId);
            Open(db, adjustment, employee, payslip, http.User.UserId(), clock, await CentresAsync(db));
        }

        await db.SaveChangesAsync();
        return TypedResults.Ok((await AdjustmentRowsAsync(db, http.User, db.PayAdjustments.AsNoTracking().Where(a => a.Id == id))).Single());
    }

    // ── For the CEO, and for everyone ────────────────────────────────────────

    private static async Task<Ok<ApprovalsView>> ApprovalsAsync(HttpContext http, EverestDbContext db)
    {
        var contracts = await db.PayContracts.AsNoTracking().Where(c => c.Approval == PayApproval.Pending).ToListAsync();
        var employees = await db.Employees.AsNoTracking().Where(e => contracts.Select(c => c.EmployeeId).Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, e => e.FullName);
        var rows = await ContractRowsAsync(db, http.User, db.PayContracts.AsNoTracking().Where(c => c.Approval == PayApproval.Pending));
        var pending = rows.Select(r =>
        {
            var employeeId = contracts.Single(c => c.Id == r.Id).EmployeeId;
            return new PendingContract(employeeId, employees.GetValueOrDefault(employeeId) ?? "", r);
        }).ToList();
        var items = await ItemRowsAsync(db, http.User, await db.PayItems.AsNoTracking().Where(i => i.Approval == PayApproval.Pending).ToListAsync());
        var adjustments = await AdjustmentRowsAsync(db, http.User, db.PayAdjustments.AsNoTracking().Where(a => a.Approval == PayApproval.Pending));
        return TypedResults.Ok(new ApprovalsView(pending, items, adjustments));
    }

    /// <summary>The signed-in employee's own payslips, and nobody else's.</summary>
    private static async Task<Ok<List<PayslipSummary>>> MineAsync(HttpContext http, EverestDbContext db)
    {
        var me = http.User.UserId();
        var slips = await db.Payslips.AsNoTracking()
            .Where(p => db.Employees.Any(e => e.Id == p.EmployeeId && e.UserId == me))
            .OrderByDescending(p => p.Month)
            .ToListAsync();
        var paid = await PaidAsync(db, slips);
        return TypedResults.Ok(slips.Select(s => new PayslipSummary(s.Id, s.Month, s.Currency, s.Net, s.DueOn, paid[s.Id])).ToList());
    }
}
