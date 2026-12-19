using Everest.Domain.Employees;
using Everest.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Everest.Infrastructure.Tests;

/// <summary>R09-04: what an employee holds and their departure file, as stored.</summary>
[Collection(DatabaseCollection.Name)]
public class DeparturesSchemaTests(DatabaseFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 11, 18);

    private async Task<(Guid EmployeeId, Guid UserId)> SetUpAsync()
    {
        await using var db = fixture.CreateContext();
        var email = $"d-{Guid.NewGuid():N}@everest.test";
        var user = new ApplicationUser { FullName = "x", Email = email, UserName = email, NormalizedEmail = email.ToUpperInvariant(), NormalizedUserName = email.ToUpperInvariant() };
        var employee = new Employee("سارة", "قبولات", Department.Admissions, "+90", new DateOnly(2025, 1, 1));
        db.Users.Add(user);
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return (employee.Id, user.Id);
    }

    [Fact]
    public async Task A_departure_with_its_handover_scope_round_trips()
    {
        var (employeeId, userId) = await SetUpAsync();
        Guid id;
        await using (var db = fixture.CreateContext())
        {
            var departure = new Departure(employeeId, Today.AddDays(5), "استقالة", userId, Now);
            departure.AllowHandover(userId, Now, Now.AddDays(2), ["leads.manage", "grants.view"], "تسليم الملفات");
            db.Departures.Add(departure);
            await db.SaveChangesAsync();
            id = departure.Id;
        }

        await using var read = fixture.CreateContext();
        var loaded = await read.Departures.SingleAsync(d => d.Id == id);
        Assert.Equal((DepartureStatus.Open, DepartureDecision.Handover), (loaded.Status, loaded.Decision));
        Assert.Equal(["grants.view", "leads.manage"], loaded.HandoverPermissions);
        Assert.Equal(Now.AddDays(2), loaded.HandoverUntil);
        Assert.True(loaded.InHandover(Now));
        var stored = await read.Database.SqlQuery<string>($"SELECT status || ':' || decision AS \"Value\" FROM departures WHERE id = {id}").SingleAsync();
        Assert.Equal("Open:Handover", stored);
    }

    [Fact]
    public async Task An_employee_has_one_open_departure_and_closed_ones_stay()
    {
        var (employeeId, userId) = await SetUpAsync();
        await using (var db = fixture.CreateContext())
        {
            var first = new Departure(employeeId, Today, null, userId, Now);
            first.Cancel(userId, Now, "بقيت");
            db.Departures.AddRange(first, new Departure(employeeId, Today, null, userId, Now));
            await db.SaveChangesAsync();
        }

        await using var again = fixture.CreateContext();
        again.Departures.Add(new Departure(employeeId, Today, null, userId, Now));
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => again.SaveChangesAsync());
        Assert.Equal("ix_departures_employee_id", Assert.IsType<PostgresException>(ex.InnerException).ConstraintName);
    }

    [Fact]
    public async Task The_database_refuses_a_handover_without_an_end_and_a_return_before_the_handing_over()
    {
        var (employeeId, userId) = await SetUpAsync();
        Guid departureId, assetId;
        await using (var db = fixture.CreateContext())
        {
            var departure = new Departure(employeeId, Today, null, userId, Now);
            var asset = new EmployeeAsset(employeeId, AssetKind.Device, "لابتوب", "SN-1", Today, null, userId);
            db.Departures.Add(departure);
            db.EmployeeAssets.Add(asset);
            await db.SaveChangesAsync();
            (departureId, assetId) = (departure.Id, asset.Id);
        }

        await using var raw = fixture.CreateContext();
        var noEnd = await Assert.ThrowsAsync<PostgresException>(() =>
            raw.Database.ExecuteSqlAsync($"UPDATE departures SET decision = 'Handover' WHERE id = {departureId}"));
        Assert.Equal("ck_departures_handover", noEnd.ConstraintName);
        var early = await Assert.ThrowsAsync<PostgresException>(() =>
            raw.Database.ExecuteSqlAsync($"UPDATE employee_assets SET returned_on = {Today.AddDays(-1)} WHERE id = {assetId}"));
        Assert.Equal("ck_employee_assets_returned", early.ConstraintName);
    }

    [Fact]
    public async Task What_an_employee_held_keeps_them_on_record()
    {
        var (employeeId, userId) = await SetUpAsync();
        await using (var db = fixture.CreateContext())
        {
            var asset = new EmployeeAsset(employeeId, AssetKind.Key, "مفتاح الخزنة", null, Today, null, userId);
            asset.Return(Today, "سُلّم", userId);
            db.EmployeeAssets.Add(asset);
            await db.SaveChangesAsync();
        }

        await using var delete = fixture.CreateContext();
        var ex = await Assert.ThrowsAsync<PostgresException>(() => delete.Employees.Where(e => e.Id == employeeId).ExecuteDeleteAsync());
        Assert.Equal("fk_employee_assets_employees_employee_id", ex.ConstraintName);
    }
}
