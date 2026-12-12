using System.Net;
using Everest.Domain.Employees;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Everest.Api.Tests;

[Collection(ApiCollection.Name)]
public class DocumentFilesTests(ApiFactory factory)
{
    private static async Task<HttpStatusCode> OpenAsync(HttpClient client, Guid fileId) =>
        (await client.GetAsync($"/api/files/{fileId}")).StatusCode;

    [Fact]
    public async Task Employee_contract_files_are_for_human_resources_only()
    {
        var document = await DocumentScenario.EmployeeContractAsync(factory);
        var admin = await factory.AdminAsync();
        var hr = await DocumentScenario.StaffInAsync(factory, Department.HumanResources);
        var documents = await DocumentScenario.StaffInAsync(factory, Department.Documents);
        var agent = await factory.NewUserAsync("Agent", (await AgentScenario.CreateAsync(factory)).AgentId);

        Assert.Equal(HttpStatusCode.OK, await OpenAsync(admin, document.FileId));
        Assert.Equal(HttpStatusCode.OK, await OpenAsync(hr.Client, document.FileId));
        Assert.Equal(HttpStatusCode.NotFound, await OpenAsync(documents.Client, document.FileId));
        Assert.Equal(HttpStatusCode.NotFound, await OpenAsync(agent, document.FileId));
    }

    [Fact]
    public async Task Old_versions_of_employee_contracts_are_protected_too()
    {
        var document = await DocumentScenario.EmployeeContractAsync(factory);
        await DocumentScenario.AddVersionAsync(factory, document.Id);
        var sales = await DocumentScenario.StaffInAsync(factory, Department.Sales);

        Assert.Equal(HttpStatusCode.NotFound, await OpenAsync(sales.Client, document.FileId));
    }

    [Fact]
    public async Task Leaving_human_resources_closes_saved_links_at_once()
    {
        var document = await DocumentScenario.EmployeeContractAsync(factory);
        var hr = await DocumentScenario.StaffInAsync(factory, Department.HumanResources);
        Assert.Equal(HttpStatusCode.OK, await OpenAsync(hr.Client, document.FileId));

        await factory.WithServicesAsync(async services =>
        {
            var db = services.GetRequiredService<EverestDbContext>();
            await db.Employees.Where(e => e.Id == hr.EmployeeId)
                .ExecuteUpdateAsync(u => u.SetProperty(e => e.Department, Department.Sales));
            return 0;
        });

        Assert.Equal(HttpStatusCode.NotFound, await OpenAsync(hr.Client, document.FileId));
    }

    [Fact]
    public async Task Other_documents_open_for_all_staff_but_not_for_agents()
    {
        var document = await DocumentScenario.CompanyContractAsync(factory);
        var staff = await factory.NewUserAsync("Staff");
        var agent = await factory.NewUserAsync("Agent", (await AgentScenario.CreateAsync(factory)).AgentId);

        Assert.Equal(HttpStatusCode.OK, await OpenAsync(staff, document.FileId));
        Assert.Equal(HttpStatusCode.NotFound, await OpenAsync(agent, document.FileId));
    }

    [Fact]
    public async Task Archived_files_open_for_admins_only()
    {
        var document = await DocumentScenario.CompanyContractAsync(factory, archived: true);
        var staff = await factory.NewUserAsync("Staff");

        Assert.Equal(HttpStatusCode.OK, await OpenAsync(await factory.AdminAsync(), document.FileId));
        Assert.Equal(HttpStatusCode.NotFound, await OpenAsync(staff, document.FileId));
    }
}
