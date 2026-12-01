using Everest.Domain.Common;
using Everest.Domain.Employees;
using Everest.Domain.Tasks;

namespace Everest.Domain.Tests;

public class WorkTaskTests
{
    private static readonly Guid Boss = Guid.NewGuid();
    private static readonly Guid Sara = Guid.NewGuid();
    private static readonly DateOnly Today = new(2026, 12, 1);

    private static WorkTask New(bool approval = false, DateOnly? due = null) =>
        new("  Call Ahmad about the receipt ", Department.Agents, Boss, Sara, due, TaskPriority.Normal, approval);

    [Fact]
    public void New_task_is_open_and_trimmed()
    {
        var task = New();
        Assert.Equal("Call Ahmad about the receipt", task.Title);
        Assert.Equal(WorkTaskStatus.Open, task.Status);
        Assert.Throws<DomainException>(() => new WorkTask(" ", Department.Agents, Boss, null, null, TaskPriority.Normal, false));
    }

    [Fact]
    public void Completing_without_approval_finishes_it()
    {
        var task = New();
        task.Complete(Sara, TestData.Now);
        Assert.Equal(WorkTaskStatus.Done, task.Status);
        Assert.Equal(Sara, task.CompletedById);
        Assert.Equal(TestData.Now, task.CompletedAt);
    }

    [Fact]
    public void Completing_with_approval_waits_for_it_then_can_be_approved()
    {
        var task = New(approval: true);
        task.Complete(Sara, TestData.Now);
        Assert.Equal(WorkTaskStatus.AwaitingApproval, task.Status);

        task.Approve(Boss, TestData.Now.AddHours(1));
        Assert.Equal(WorkTaskStatus.Done, task.Status);
        Assert.Equal(Boss, task.ApprovedById);
    }

    [Fact]
    public void Returned_task_goes_back_to_open_with_the_note()
    {
        var task = New(approval: true);
        task.Complete(Sara, TestData.Now);

        Assert.Throws<DomainException>(() => task.Return(" ", Boss, TestData.Now));
        task.Return("ناقص صورة الجواز", Boss, TestData.Now);

        Assert.Equal(WorkTaskStatus.Open, task.Status);
        Assert.Equal("ناقص صورة الجواز", task.ReturnNote);
        Assert.Null(task.CompletedAt);
    }

    [Fact]
    public void Steps_out_of_order_are_refused()
    {
        var task = New();
        Assert.Throws<DomainException>(() => task.Approve(Boss, TestData.Now));
        Assert.Throws<DomainException>(() => task.Return("x", Boss, TestData.Now));
        task.Complete(Sara, TestData.Now);
        Assert.Throws<DomainException>(() => task.Complete(Sara, TestData.Now));
        Assert.Throws<DomainException>(() => task.Update("x", null, Department.Agents, null, null, TaskPriority.High, false, null, null));

        task.Reopen();
        Assert.Equal(WorkTaskStatus.Open, task.Status);
        Assert.Null(task.CompletedById);
    }

    [Fact]
    public void Overdue_means_past_due_and_not_done()
    {
        var task = New(due: Today.AddDays(-1));
        Assert.True(task.IsOverdueOn(Today));
        Assert.False(New(due: Today).IsOverdueOn(Today));
        Assert.False(New().IsOverdueOn(Today));

        task.Complete(Sara, TestData.Now);
        Assert.False(task.IsOverdueOn(Today));
    }

    [Fact]
    public void Finished_work_waiting_for_approval_is_not_overdue()
    {
        var task = New(approval: true, due: Today.AddDays(-3));
        task.Complete(Sara, TestData.Now);
        Assert.Equal(WorkTaskStatus.AwaitingApproval, task.Status);
        Assert.False(task.IsOverdueOn(Today));
    }

    [Fact]
    public void A_task_links_to_a_student_or_an_agent_not_both()
    {
        var task = New();
        task.Update("x", "details", Department.Admissions, null, null, TaskPriority.High, true, Guid.NewGuid(), null);
        Assert.NotNull(task.StudentId);
        Assert.Equal(TaskPriority.High, task.Priority);
        Assert.Throws<DomainException>(() =>
            task.Update("x", null, Department.Admissions, null, null, TaskPriority.Normal, false, Guid.NewGuid(), Guid.NewGuid()));
    }
}
