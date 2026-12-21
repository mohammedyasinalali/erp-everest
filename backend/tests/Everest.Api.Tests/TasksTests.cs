using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Everest.Api.Auth;
using Everest.Api.Search;
using Everest.Api.Tasks;
using Everest.Domain.Tasks;

namespace Everest.Api.Tests;

/// <summary>The test clock is Monday 16 Nov 2026.</summary>
[Collection(ApiCollection.Name)]
public class TasksTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = ProgramsTests.Json;

    private static async Task<Guid> MeAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;

    private static object Body(string title, Guid? assigneeId = null, string? dueOn = "2026-11-20", bool approval = false,
        string department = "Agents", Guid? studentId = null, Guid? agentId = null, string priority = "Normal") => new
        {
            title, description = (string?)null, department, assigneeId, dueOn, priority, requiresApproval = approval, studentId, agentId,
        };

    private static async Task<TaskRow> CreateAsync(HttpClient client, object body)
    {
        var response = await client.PostAsJsonAsync("/api/tasks", body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TaskRow>(Json))!;
    }

    private static async Task<List<TaskRow>> ListAsync(HttpClient client, string query) =>
        (await client.GetFromJsonAsync<List<TaskRow>>($"/api/tasks?{query}", Json))!;

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static async Task<List<JsonElement>> NotificationsAsync(HttpClient client)
    {
        using var json = JsonDocument.Parse(await client.GetStringAsync("/api/notifications"));
        return json.RootElement.GetProperty("items").EnumerateArray().Select(e => e.Clone()).ToList();
    }

    [Fact]
    public async Task Boss_assigns_sara_finishes_and_the_boss_approves()
    {
        var boss = await factory.NewUserAsync("Staff", position: "AdmissionsManager");
        var sara = await factory.NewUserAsync("Staff");
        var saraId = await MeAsync(sara);
        var tag = Guid.NewGuid().ToString("N")[..8];

        var task = await CreateAsync(boss, Body($"Call Ahmad {tag}", saraId, approval: true, priority: "High"));
        Assert.Equal(WorkTaskStatus.Open, task.Status);
        Assert.Equal(saraId, task.Assignee!.Id);
        Assert.False(task.Overdue);
        Assert.Contains(await NotificationsAsync(sara), n => n.GetProperty("type").GetString() == "TaskAssigned"
            && n.GetProperty("data").GetProperty("title").GetString() == $"Call Ahmad {tag}");

        var mine = Assert.Single(await ListAsync(sara, $"view=Mine&search={tag}"));
        Assert.True(mine.CanComplete);
        Assert.False(mine.CanApprove);
        Assert.False(mine.CanEdit);

        var done = await sara.PostAsync($"/api/tasks/{task.Id}/complete", null);
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        Assert.Equal(WorkTaskStatus.AwaitingApproval, (await done.Content.ReadFromJsonAsync<TaskRow>(Json))!.Status);
        Assert.Contains(await NotificationsAsync(boss), n => n.GetProperty("type").GetString() == "TaskAwaitingApproval");

        // Sara can't approve her own work; the boss can.
        Assert.Equal(HttpStatusCode.Forbidden, (await sara.PostAsync($"/api/tasks/{task.Id}/approve", null)).StatusCode);
        var created = Assert.Single(await ListAsync(boss, $"view=Created&filter=Awaiting&search={tag}"));
        Assert.True(created.CanApprove);
        var approved = await boss.PostAsync($"/api/tasks/{task.Id}/approve", null);
        Assert.Equal(WorkTaskStatus.Done, (await approved.Content.ReadFromJsonAsync<TaskRow>(Json))!.Status);
        Assert.Contains(await NotificationsAsync(sara), n => n.GetProperty("type").GetString() == "TaskApproved");

        Assert.Empty(await ListAsync(sara, $"view=Mine&search={tag}"));
        Assert.Single(await ListAsync(sara, $"view=Mine&filter=Done&search={tag}"));
    }

    [Fact]
    public async Task Returned_task_comes_back_with_the_note()
    {
        var boss = await factory.NewUserAsync("Staff", position: "AdmissionsManager");
        var sara = await factory.NewUserAsync("Staff");
        var task = await CreateAsync(boss, Body("Collect passport", await MeAsync(sara), approval: true));
        await sara.PostAsync($"/api/tasks/{task.Id}/complete", null);

        var blank = await boss.PostAsJsonAsync($"/api/tasks/{task.Id}/return", new { note = " " });
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);
        var returned = await boss.PostAsJsonAsync($"/api/tasks/{task.Id}/return", new { note = "ناقص صفحة الختم" });
        var row = (await returned.Content.ReadFromJsonAsync<TaskRow>(Json))!;
        Assert.Equal(WorkTaskStatus.Open, row.Status);
        Assert.Equal("ناقص صفحة الختم", row.ReturnNote);
        var note = Assert.Single(await NotificationsAsync(sara), n => n.GetProperty("type").GetString() == "TaskReturned");
        Assert.Equal("ناقص صفحة الختم", note.GetProperty("data").GetProperty("note").GetString());

        var again = await boss.PostAsync($"/api/tasks/{task.Id}/approve", null);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("task_changed", await CodeAsync(again));
    }

    [Fact]
    public async Task Tasks_without_approval_finish_at_once_and_can_be_reopened()
    {
        var sara = await factory.NewUserAsync("Staff", position: "SalesManager");
        var task = await CreateAsync(sara, Body("Scan contract", await MeAsync(sara)));
        var done = (await (await sara.PostAsync($"/api/tasks/{task.Id}/complete", null)).Content.ReadFromJsonAsync<TaskRow>(Json))!;
        Assert.Equal(WorkTaskStatus.Done, done.Status);

        var reopened = (await (await sara.PostAsync($"/api/tasks/{task.Id}/reopen", null)).Content.ReadFromJsonAsync<TaskRow>(Json))!;
        Assert.Equal(WorkTaskStatus.Open, reopened.Status);
    }

    [Fact]
    public async Task Only_the_creator_or_an_admin_edits_and_deletes()
    {
        var boss = await factory.NewUserAsync("Staff", position: "AdmissionsManager");
        var sara = await factory.NewUserAsync("Staff");
        var admin = await factory.AdminAsync();
        var task = await CreateAsync(boss, Body("Edit me", await MeAsync(sara)));

        Assert.Equal(HttpStatusCode.Forbidden, (await sara.PutAsJsonAsync($"/api/tasks/{task.Id}", Body("Hijacked"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sara.DeleteAsync($"/api/tasks/{task.Id}")).StatusCode);

        var edited = await admin.PutAsJsonAsync($"/api/tasks/{task.Id}", Body("Edited", null, dueOn: null, department: "Documents"));
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        var row = (await edited.Content.ReadFromJsonAsync<TaskRow>(Json))!;
        Assert.Equal("Edited", row.Title);
        Assert.Null(row.Assignee);

        Assert.Equal(HttpStatusCode.NoContent, (await boss.DeleteAsync($"/api/tasks/{task.Id}")).StatusCode);
    }

    [Fact]
    public async Task Bad_input_is_refused()
    {
        var staff = await factory.NewUserAsync("Staff", position: "SalesManager");
        Assert.Equal(HttpStatusCode.BadRequest, (await staff.PostAsJsonAsync("/api/tasks", Body(" "))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await staff.PostAsJsonAsync("/api/tasks", Body("x", Guid.NewGuid()))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await staff.PostAsJsonAsync("/api/tasks", Body("x", studentId: Guid.NewGuid()))).StatusCode);

        // An agent's login can't be given a task.
        var agentId = (await AgentScenario.CreateAsync(factory)).AgentId;
        var agent = await factory.NewUserAsync("Agent", agentId);
        Assert.Equal(HttpStatusCode.BadRequest, (await staff.PostAsJsonAsync("/api/tasks", Body("x", await MeAsync(agent)))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync("/api/tasks")).StatusCode);
    }

    [Fact]
    public async Task Overdue_filter_links_and_summary()
    {
        var boss = await factory.NewUserAsync("Staff", position: "AdmissionsManager");
        var bossId = await MeAsync(boss);
        var scenario = await AgentScenario.CreateAsync(factory);
        var tag = Guid.NewGuid().ToString("N")[..8];
        var late = await CreateAsync(boss, Body($"Late {tag}", bossId, dueOn: "2026-11-10", agentId: scenario.AgentId, department: "Documents"));
        await CreateAsync(boss, Body($"Later {tag}", bossId, dueOn: "2026-12-10", department: "Documents"));
        Assert.True(late.Overdue);
        Assert.Equal(scenario.AgentId, late.Agent!.Id);
        Assert.Equal(scenario.AgentName, late.Agent.Name);

        var overdue = await ListAsync(boss, $"view=All&filter=Overdue&search={tag}");
        Assert.Equal([late.Id], overdue.Select(t => t.Id));
        var open = await ListAsync(boss, $"view=Mine&search={tag}");
        Assert.Equal(late.Id, open[0].Id); // overdue first

        var summary = (await boss.GetFromJsonAsync<TasksSummary>("/api/tasks/summary", Json))!;
        Assert.True(summary.Overdue >= 1);
        Assert.Equal(2, summary.MineOpen);
        var docs = Assert.Single(summary.Departments, d => d.Department == Everest.Domain.Employees.Department.Documents);
        Assert.True(docs.Total >= 2);

        var counts = (await boss.GetFromJsonAsync<NavCounts>("/api/nav/counts", Json))!;
        Assert.Equal(2, counts.MyTasks);

        // Finished and waiting for approval: no longer overdue.
        var lateApproval = await CreateAsync(boss, Body($"Late approval {tag}", bossId, dueOn: "2026-11-10", approval: true));
        await boss.PostAsync($"/api/tasks/{lateApproval.Id}/complete", null);
        Assert.DoesNotContain(await ListAsync(boss, $"view=All&filter=Overdue&search={tag}"), t => t.Id == lateApproval.Id);
    }

    [Theory]
    [InlineData("Employee")]
    [InlineData("Marketing")]
    [InlineData("Hospitality")]
    public async Task Only_managers_give_tasks_to_others(string position)
    {
        var employee = await factory.NewUserAsync("Staff", position: position);
        var colleague = await factory.NewUserAsync("Staff", position: "Employee");
        var me = await MeAsync(employee);
        var other = await MeAsync(colleague);

        // Not to a colleague, not to a department for anyone in it to take, and not to themselves either.
        Assert.Equal(HttpStatusCode.Forbidden, (await employee.PostAsJsonAsync("/api/tasks", Body("For you", other))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await employee.PostAsJsonAsync("/api/tasks", Body("For anyone"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await employee.PostAsJsonAsync("/api/tasks", Body("For me", me))).StatusCode);

        // A manager gives them one: they finish it, but don't edit it.
        var manager = await factory.NewUserAsync("Staff", position: "AdmissionsManager");
        var given = await CreateAsync(manager, Body("For you", me));
        Assert.Equal(me, given.Assignee!.Id);
        var seen = Assert.Single(await ListAsync(employee, "view=Mine"), t => t.Id == given.Id);
        Assert.True(seen.CanComplete);
        Assert.False(seen.CanEdit);
        Assert.Equal(HttpStatusCode.Forbidden, (await employee.PutAsJsonAsync($"/api/tasks/{given.Id}", Body("Mine now", me))).StatusCode);
        Assert.Equal(other, (await CreateAsync(manager, Body("For you", other))).Assignee!.Id);
    }

    [Fact]
    public async Task Assignees_are_active_company_users()
    {
        var staff = await factory.NewUserAsync("Staff");
        var me = await MeAsync(staff);
        var people = (await staff.GetFromJsonAsync<List<Everest.Api.Students.NamedRef>>("/api/tasks/assignees", Json))!;
        Assert.Contains(people, p => p.Id == me);
    }
}
