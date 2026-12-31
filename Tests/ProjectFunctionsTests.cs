using System.Net;
using System.Text.Json;
using API.Functions.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using NUnit.Framework;
using Services.Database;
using Services.Organisations;
using Services.Projects;
using Shared.Organisations;
using Shared.Projects;

namespace Tests;

[TestFixture]
public sealed class ProjectFunctionsTests
{
    [Test]
    public async Task Crud_ValidProject_PersistsProjectAndOrganisationReference()
    {
        await using var context = new DatabaseContext(Options());
        context.Organisations.AddRange(
            new Organisation
            {
                Id = "team",
                AzureDevOpsOrganisationUrl = "https://dev.azure.com/team"
            },
            new Organisation
            {
                Id = "other",
                AzureDevOpsOrganisationUrl = "https://dev.azure.com/other"
            });
        await context.SaveChangesAsync();
        var registry = new ProjectRegistry(new EfProjectRepository(context), new EfOrganisationRepository(context));
        var create = new CreateProject(registry);
        var list = new ListProjects(registry);
        var get = new GetProject(registry);
        var update = new UpdateProject(registry);
        var delete = new DeleteProject(registry);
        const string initial = "{\"id\":\"project-1\",\"organisationId\":\"team\",\"azureDevOpsProjectName\":\"Factory\"}";

        var created = await create.Run(FunctionTestResponses.Request(initial), default);
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        using var createdDocument = FunctionTestResponses.ReadJson(created);
        var projectId = createdDocument.RootElement.GetProperty("id").GetString()!;
        Assert.That(Guid.TryParseExact(projectId, "N", out _), Is.True);
        using (var listed = FunctionTestResponses.ReadJson(await list.Run(FunctionTestResponses.Request(), default)))
        {
            Assert.That(listed.RootElement.GetArrayLength(), Is.EqualTo(1));
            Assert.That(listed.RootElement[0].GetProperty("organisationId").GetString(), Is.EqualTo("team"));
            Assert.That(listed.RootElement[0].GetProperty("azureDevOpsProjectName").GetString(), Is.EqualTo("Factory"));
        }

        Assert.That((await get.Run(FunctionTestResponses.Request(), projectId, default)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var moved = $"{{\"id\":\"{projectId}\",\"organisationId\":\"other\",\"azureDevOpsProjectName\":\"Factory\"}}";
        Assert.That((await update.Run(FunctionTestResponses.Request(moved), projectId, default)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        var changed = $"{{\"id\":\"{projectId}\",\"azureDevOpsProjectName\":\"Factory Next\"}}";
        Assert.That((await update.Run(FunctionTestResponses.Request(changed), projectId, default)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using (var updated = FunctionTestResponses.ReadJson(await get.Run(FunctionTestResponses.Request(), projectId, default)))
        {
            Assert.That(updated.RootElement.GetProperty("azureDevOpsProjectName").GetString(), Is.EqualTo("Factory Next"));
            Assert.That(updated.RootElement.GetProperty("organisationId").GetString(), Is.EqualTo("team"));
        }

        Assert.That((await delete.Run(FunctionTestResponses.Request(), projectId, default)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That((await get.Run(FunctionTestResponses.Request(), projectId, default)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Create_RepeatedRequestedProjectId_GeneratesDistinctIds()
    {
        await using var context = new DatabaseContext(Options());
        context.Organisations.AddRange(
            new Organisation
            {
                Id = "team",
                AzureDevOpsOrganisationUrl = "https://dev.azure.com/team"
            },
            new Organisation
            {
                Id = "other",
                AzureDevOpsOrganisationUrl = "https://dev.azure.com/other"
            });
        await context.SaveChangesAsync();
        var registry = new ProjectRegistry(new EfProjectRepository(context), new EfOrganisationRepository(context));
        var create = new CreateProject(registry);

        var first = await create.Run(FunctionTestResponses.Request("{\"id\":\"project-1\",\"organisationId\":\"team\",\"azureDevOpsProjectName\":\"Factory\"}"), default);
        var second = await create.Run(FunctionTestResponses.Request("{\"id\":\"project-1\",\"organisationId\":\"other\",\"azureDevOpsProjectName\":\"Factory\"}"), default);

        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        using var firstDocument = FunctionTestResponses.ReadJson(first);
        using var secondDocument = FunctionTestResponses.ReadJson(second);
        Assert.That(secondDocument.RootElement.GetProperty("id").GetString(), Is.Not.EqualTo(firstDocument.RootElement.GetProperty("id").GetString()));
    }

    [Test]
    public async Task Create_RepeatedRequestedProjectIdWithinOrganisation_GeneratesDistinctIds()
    {
        await using var context = new DatabaseContext(Options());
        context.Organisations.Add(new Organisation
        {
            Id = "team",
            AzureDevOpsOrganisationUrl = "https://dev.azure.com/team"
        });
        await context.SaveChangesAsync();
        var registry = new ProjectRegistry(new EfProjectRepository(context), new EfOrganisationRepository(context));
        var create = new CreateProject(registry);
        const string body = "{\"id\":\"project-1\",\"organisationId\":\"team\",\"azureDevOpsProjectName\":\"Factory\"}";

        var first = await create.Run(FunctionTestResponses.Request(body), default);
        var second = await create.Run(FunctionTestResponses.Request(body), default);
        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        using var firstDocument = FunctionTestResponses.ReadJson(first);
        using var secondDocument = FunctionTestResponses.ReadJson(second);
        Assert.That(secondDocument.RootElement.GetProperty("id").GetString(), Is.Not.EqualTo(firstDocument.RootElement.GetProperty("id").GetString()));
    }

    [TestCase("{\"id\":\"project-1\",\"organisationId\":\"missing\",\"azureDevOpsProjectName\":\"Factory\"}")]
    [TestCase("{\"id\":\"project-1\",\"organisationId\":\"team\",\"azureDevOpsProjectName\":\" \"}")]
    public async Task Create_InvalidProject_ReturnsBadRequest(string body)
    {
        await using var context = new DatabaseContext(Options());
        context.Organisations.Add(new Organisation
        {
            Id = "team",
            AzureDevOpsOrganisationUrl = "https://dev.azure.com/team"
        });
        await context.SaveChangesAsync();
        var registry = new ProjectRegistry(new EfProjectRepository(context), new EfOrganisationRepository(context));

        Assert.That((await new CreateProject(registry).Run(FunctionTestResponses.Request(body), default)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Update_NullOrganisationId_ReturnsBadRequest()
    {
        await using var context = new DatabaseContext(Options());
        context.Organisations.Add(new Organisation
        {
            Id = "team",
            AzureDevOpsOrganisationUrl = "https://dev.azure.com/team"
        });
        await context.SaveChangesAsync();
        var registry = new ProjectRegistry(new EfProjectRepository(context), new EfOrganisationRepository(context));

        var response = await new UpdateProject(registry).Run(FunctionTestResponses.Request("{\"id\":\"project-1\",\"organisationId\":null,\"azureDevOpsProjectName\":\"Factory\"}"), "project-1", default);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public void CosmosModel_Project_UsesOrganisationPartitionKeyAndOrganisationReference()
    {
        using var context = new DatabaseContext(new DbContextOptionsBuilder<DatabaseContext>()
            .UseCosmos("https://localhost:8081", Convert.ToBase64String(new byte[64]), "test").Options);
        var entity = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Project))!;

        Assert.Multiple(() =>
        {
            Assert.That(entity.GetContainer(), Is.EqualTo("Projects"));
            Assert.That(entity.GetPartitionKeyPropertyNames(), Is.EqualTo(new[] { nameof(Project.OrganisationId) }));
            Assert.That(entity.FindPrimaryKey()!.Properties.Select(property => property.Name),
                Is.EqualTo(new[] { nameof(Project.OrganisationId), nameof(Project.Id) }));
            Assert.That(entity.FindProperty(nameof(Project.Id))!.GetJsonPropertyName(), Is.EqualTo("id"));
            Assert.That(entity.FindProperty(nameof(Project.OrganisationId))!.GetJsonPropertyName(), Is.EqualTo(nameof(Project.OrganisationId)));
            Assert.That(entity.FindProperty(nameof(Project.AzureDevOpsProjectName))!.GetJsonPropertyName(), Is.EqualTo(nameof(Project.AzureDevOpsProjectName)));
        });
    }

    private static DbContextOptions<DatabaseContext> Options() =>
        new DbContextOptionsBuilder<DatabaseContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

}
