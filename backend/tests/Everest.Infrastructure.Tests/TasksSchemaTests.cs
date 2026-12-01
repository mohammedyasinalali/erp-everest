using Everest.Domain.Employees;
using Everest.Domain.Students;
using Everest.Domain.Tasks;
using Everest.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;

namespace Everest.Infrastructure.Tests;

[Collection(DatabaseCollection.Name)]
public class TasksSchemaTests(DatabaseFixture fixture)
{
    private async Task<Guid> UserAsync()
    {
        await using var db = fixture.CreateContext();
        var email = $"t-{Guid.NewGuid():N}@everest.test";
        var user = new ApplicationUser { FullName = "x", Email = email, UserName = email, NormalizedEmail = email.ToUpperInvariant(), NormalizedUserName = email.ToUpperInvariant() };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    [Fact]
    public async Task Task_round_trips_through_its_steps()
    {
        var boss = await UserAsync();
        var sara = await UserAsync();
        var at = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        Guid id;
        await using (var db = fixture.CreateContext())
        {
            var student = new Student("عمر الشامي");
            db.Students.Add(student);
            var task = new WorkTask("Call", Department.Agents, boss, sara, new DateOnly(2026, 12, 5), TaskPriority.High, true, "details");
            task.Update("Call", "details", Department.Agents, sara, new DateOnly(2026, 12, 5), TaskPriority.High, true, student.Id, null);
            task.Complete(sara, at);
            db.Tasks.Add(task);
            await db.SaveChangesAsync();
            id = task.Id;
        }

        await using (var db = fixture.CreateContext())
        {
            var task = await db.Tasks.SingleAsync(t => t.Id == id);
            Assert.Equal(WorkTaskStatus.AwaitingApproval, task.Status);
            Assert.Equal(TaskPriority.High, task.Priority);
            Assert.NotNull(task.StudentId);
            task.Approve(boss, at);
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            var stored = await db.Database.SqlQuery<string>($"SELECT status || ':' || department AS \"Value\" FROM tasks WHERE id = {id}").SingleAsync();
            Assert.Equal("Done:Agents", stored);
            // Deleting the student keeps the task, unlinked.
            var studentId = (await db.Tasks.SingleAsync(t => t.Id == id)).StudentId;
            await db.Students.Where(s => s.Id == studentId).ExecuteDeleteAsync();
            Assert.Null((await db.Tasks.AsNoTracking().SingleAsync(t => t.Id == id)).StudentId);
        }
    }

    [Fact]
    public async Task Concurrent_completions_conflict()
    {
        var boss = await UserAsync();
        Guid id;
        await using (var db = fixture.CreateContext())
        {
            var task = new WorkTask("Race", Department.Documents, boss, boss, null, TaskPriority.Normal, false);
            db.Tasks.Add(task);
            await db.SaveChangesAsync();
            id = task.Id;
        }

        await using var one = fixture.CreateContext();
        await using var two = fixture.CreateContext();
        var a = await one.Tasks.SingleAsync(t => t.Id == id);
        var b = await two.Tasks.SingleAsync(t => t.Id == id);
        a.Complete(boss, DateTimeOffset.UtcNow);
        b.Complete(boss, DateTimeOffset.UtcNow);
        await one.SaveChangesAsync();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => two.SaveChangesAsync());
    }
}
