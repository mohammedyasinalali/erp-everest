using System.Net;
using System.Net.Http.Json;
using Everest.Api.Agents;
using Everest.Domain.Students;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Tests;

[Collection(ApiCollection.Name)]
public class ReceiptOwnershipTests(ApiFactory factory)
{
    [Fact]
    public async Task After_a_student_moves_agent_each_agent_sees_only_the_receipt_files_they_sent()
    {
        var first = await AgentScenario.CreateAsync(factory);
        var second = await AgentScenario.CreateAsync(factory);
        var firstAgent = await factory.NewUserAsync("Agent", first.AgentId);
        var secondAgent = await factory.NewUserAsync("Agent", second.AgentId);
        var admin = await factory.AdminAsync();

        // Omar's receipt was sent by the first agent; then Omar moves to the second.
        var (studentId, studentName, installmentId) = await factory.WithDbAsync(async db =>
        {
            var r = await db.PaymentReceipts.Include(x => x.Installment).ThenInclude(i => i.Enrollment).ThenInclude(e => e.Student)
                .SingleAsync(x => x.Id == first.PendingReceiptId);
            Assert.Equal(first.AgentId, r.AgentId);
            return (r.Installment.Enrollment.StudentId, r.Installment.Enrollment.Student.FullName, r.InstallmentId);
        });
        var moved = await admin.PutAsJsonAsync($"/api/students/{studentId}", new
        {
            firstName = studentName, lastName = "الحسن", nationality = (string?)null, passportNumber = (string?)null,
            phone = (string?)null, email = (string?)null, agentId = second.AgentId,
        });
        moved.EnsureSuccessStatusCode();

        // The new agent sees the installment and that a receipt is waiting, but not the old agent's file.
        var rows = (await secondAgent.GetFromJsonAsync<List<AgentInstallmentRow>>("/api/portal/installments", ProgramsTests.Json))!;
        var row = Assert.Single(rows, r => r.Id == installmentId);
        Assert.Equal(InstallmentStatus.PendingReview, row.Status);
        Assert.NotNull(row.LatestReceipt);
        Assert.Null(row.LatestReceipt!.File);
        Assert.Equal(HttpStatusCode.NotFound, (await secondAgent.GetAsync($"/api/files/{first.PendingReceiptFileId}")).StatusCode);

        // The agent who sent it can still open it; staff see everything.
        Assert.Equal(HttpStatusCode.OK, (await firstAgent.GetAsync($"/api/files/{first.PendingReceiptFileId}")).StatusCode);
        var staffRows = (await admin.GetFromJsonAsync<List<AgentInstallmentRow>>($"/api/agents/{second.AgentId}/installments", ProgramsTests.Json))!;
        Assert.NotNull(Assert.Single(staffRows, r => r.Id == installmentId).LatestReceipt!.File);
    }
}
