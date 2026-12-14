using Everest.Domain.Employees;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Everest.Infrastructure.Tests;

[Collection(DatabaseCollection.Name)]
public class EmployeesSchemaTests(DatabaseFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Monday = new(2026, 11, 16);

    private async Task<Guid> NewEmployeeAsync()
    {
        await using var db = fixture.CreateContext();
        var employee = new Employee("سارة", "قبولات", Department.Admissions, "+90", new DateOnly(2025, 1, 1));
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee.Id;
    }

    [Fact]
    public async Task Employee_with_leave_round_trips()
    {
        var id = await NewEmployeeAsync();
        await using (var db = fixture.CreateContext())
        {
            var employee = await db.Employees.Include(e => e.LeaveRequests).SingleAsync(e => e.Id == id);
            employee.RequestLeave(LeaveType.Annual, Monday, Monday.AddDays(4), "سفر", null, Now);
            await db.SaveChangesAsync();
        }

        await using var read = fixture.CreateContext();
        var loaded = await read.Employees.Include(e => e.LeaveRequests).SingleAsync(e => e.Id == id);
        var request = Assert.Single(loaded.LeaveRequests);
        Assert.Equal(5, request.WorkingDayCount);
        Assert.Equal(Department.Admissions, loaded.Department);
        Assert.Equal(LeaveStatus.Pending, request.Status);
    }

    [Fact]
    public async Task Database_blocks_overlapping_live_leave_even_if_the_app_misses_it()
    {
        var id = await NewEmployeeAsync();

        // Two requests racing: each loads the employee before the other's request is saved.
        await using var first = fixture.CreateContext();
        await using var second = fixture.CreateContext();
        var a = await first.Employees.Include(e => e.LeaveRequests).SingleAsync(e => e.Id == id);
        var b = await second.Employees.Include(e => e.LeaveRequests).SingleAsync(e => e.Id == id);
        a.RequestLeave(LeaveType.Annual, Monday, Monday.AddDays(2), null, null, Now);
        b.RequestLeave(LeaveType.Sick, Monday.AddDays(2), Monday.AddDays(3), null, null, Now);
        await first.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => second.SaveChangesAsync());
        Assert.Equal("ex_leave_requests_no_overlap", Assert.IsType<PostgresException>(ex.InnerException).ConstraintName);
    }

    [Fact]
    public async Task Rejected_leave_does_not_block_the_same_days()
    {
        var id = await NewEmployeeAsync();
        await using var db = fixture.CreateContext();
        var employee = await db.Employees.Include(e => e.LeaveRequests).SingleAsync(e => e.Id == id);
        var request = employee.RequestLeave(LeaveType.Annual, Monday, Monday, null, null, Now);
        await db.SaveChangesAsync();

        await db.Database.ExecuteSqlAsync($"UPDATE leave_requests SET status = 'Cancelled', step = NULL WHERE id = {request.Id}");
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO leave_requests (id, employee_id, type, starts_on, ends_on, working_day_count, status, step, requested_at, created_at, updated_at) VALUES ({Guid.NewGuid()}, {id}, 'Annual', {Monday}, {Monday}, 1, 'Pending', 'Deputy', now(), now(), now())");
        Assert.Equal(2, await db.LeaveRequests.CountAsync(r => r.EmployeeId == id));
    }

    [Fact]
    public async Task Database_requires_a_leaving_date_for_employees_who_left()
    {
        var id = await NewEmployeeAsync();
        await using var db = fixture.CreateContext();
        var ex = await Assert.ThrowsAsync<PostgresException>(() =>
            db.Database.ExecuteSqlAsync($"UPDATE employees SET status = 'Left' WHERE id = {id}"));
        Assert.Equal("ck_employees_left", ex.ConstraintName);
    }
}
