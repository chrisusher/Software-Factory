using System.Net;
using System.Text;
using System.Text.Json;
using API.Functions.Projects;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Moq;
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

        Assert.That((await create.Run(Request(initial), default)).StatusCode, Is.EqualTo(HttpStatusCode.Created));
        using (var listed = Read(await list.Run(Request(), default)))
        {
            Assert.That(listed.RootElement.GetArrayLength(), Is.EqualTo(1));
            Assert.That(listed.RootElement[0].GetProperty("organisationId").GetString(), Is.EqualTo("team"));
            Assert.That(listed.RootElement[0].GetProperty("azureDevOpsProjectName").GetString(), Is.EqualTo("Factory"));
        }

        Assert.That((await get.Run(Request(), "team", "project-1", default)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        const string moved = "{\"id\":\"project-1\",\"organisationId\":\"other\",\"azureDevOpsProjectName\":\"Factory\"}";
        Assert.That((await update.Run(Request(moved), "team", "project-1", default)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        const string changed = "{\"id\":\"project-1\",\"organisationId\":\"team\",\"azureDevOpsProjectName\":\"Factory Next\"}";
        Assert.That((await update.Run(Request(changed), "team", "project-1", default)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using (var updated = Read(await get.Run(Request(), "team", "project-1", default)))
        {
            Assert.That(updated.RootElement.GetProperty("azureDevOpsProjectName").GetString(), Is.EqualTo("Factory Next"));
        }

        Assert.That((await delete.Run(Request(), "team", "project-1", default)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That((await get.Run(Request(), "team", "project-1", default)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Create_SameProjectIdAcrossOrganisations_CreatesAndReadsBothProjects()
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

        var first = await create.Run(Request("{\"id\":\"project-1\",\"organisationId\":\"team\",\"azureDevOpsProjectName\":\"Factory\"}"), default);
        var second = await create.Run(Request("{\"id\":\"project-1\",\"organisationId\":\"other\",\"azureDevOpsProjectName\":\"Factory\"}"), default);

        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        using var teamProject = Read(await new GetProject(registry).Run(Request(), "team", "project-1", default));
        using var otherProject = Read(await new GetProject(registry).Run(Request(), "other", "project-1", default));

        Assert.That(teamProject.RootElement.GetProperty("organisationId").GetString(), Is.EqualTo("team"));
        Assert.That(otherProject.RootElement.GetProperty("organisationId").GetString(), Is.EqualTo("other"));
    }

    [Test]
    public async Task Create_ProjectIdAlreadyUsedInOrganisation_ReturnsConflict()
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

        Assert.That((await create.Run(Request(body), default)).StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That((await create.Run(Request(body), default)).StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
    }

    [TestCase("{\"id\":\"bad/id\",\"organisationId\":\"team\",\"azureDevOpsProjectName\":\"Factory\"}")]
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

        Assert.That((await new CreateProject(registry).Run(Request(body), default)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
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

        var response = await new UpdateProject(registry).Run(Request("{\"id\":\"project-1\",\"organisationId\":null,\"azureDevOpsProjectName\":\"Factory\"}"), "team", "project-1", default);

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
            Assert.That(entity.FindProperty(nameof(Project.OrganisationId))!.GetJsonPropertyName(), Is.EqualTo("orgId"));
            Assert.That(entity.FindProperty(nameof(Project.AzureDevOpsProjectName))!.GetJsonPropertyName(), Is.EqualTo(nameof(Project.AzureDevOpsProjectName)));
        });
    }

    private static DbContextOptions<DatabaseContext> Options() =>
        new DbContextOptionsBuilder<DatabaseContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

    private static HttpRequestData Request(string body = "")
    {
        var context = Mock.Of<FunctionContext>();
        var response = new Mock<HttpResponseData>(context);
        response.SetupAllProperties();
        response.Object.Body = new MemoryStream();
        response.Object.Headers = new HttpHeadersCollection();
        var request = new Mock<HttpRequestData>(context);
        request.SetupGet(item => item.Body).Returns(new MemoryStream(Encoding.UTF8.GetBytes(body)));
        request.Setup(item => item.CreateResponse()).Returns(response.Object);

        return request.Object;
    }

    private static JsonDocument Read(HttpResponseData response)
    {
        response.Body.Position = 0;

        return JsonDocument.Parse(response.Body);
    }
}
