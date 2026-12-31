using System.Net;
using API.Functions.Factories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using NUnit.Framework;
using Services.Database;
using Services.Factories;
using Services.Projects;
using Shared.Factories;
using Shared.Organisations;
using Shared.Projects;

namespace Tests;

[TestFixture]
public sealed class FactoryFunctionsTests
{
    [Test]
    public async Task Crud_ValidFactory_PersistsProjectReference()
    {
        await using var context = new DatabaseContext(Options());
        context.Organisations.Add(new Organisation
        {
            Id = "team",
            AzureDevOpsOrganisationUrl = "https://dev.azure.com/team"
        });
        context.Projects.Add(new Project
        {
            Id = "project-1",
            OrganisationId = "team",
            AzureDevOpsProjectName = "Project"
        });
        await context.SaveChangesAsync();
        var registry = new FactoryRegistry(new EfFactoryRepository(context), new EfProjectRepository(context));
        var create = new CreateFactory(registry);
        var list = new ListFactories(registry);
        var get = new GetFactory(registry);
        var update = new UpdateFactory(registry);
        var delete = new DeleteFactory(registry);

        Assert.That((await create.Run(FunctionTestResponses.Request("{\"id\":\"factory-1\",\"organisationId\":\"team\",\"projectId\":\"project-1\",\"name\":\"Factory\"}"), default)).StatusCode, Is.EqualTo(HttpStatusCode.Created));
        using (var listed = FunctionTestResponses.ReadJson(await list.Run(FunctionTestResponses.Request(), default)))
        {
            Assert.That(listed.RootElement.GetArrayLength(), Is.EqualTo(1));
            Assert.That(listed.RootElement[0].GetProperty("projectId").GetString(), Is.EqualTo("project-1"));
        }

        Assert.That((await get.Run(FunctionTestResponses.Request(), "team", "project-1", "factory-1", default)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await update.Run(FunctionTestResponses.Request("{\"id\":\"factory-1\",\"organisationId\":\"team\",\"projectId\":\"project-1\",\"name\":\"Factory Next\"}"), "team", "project-1", "factory-1", default)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await delete.Run(FunctionTestResponses.Request(), "team", "project-1", "factory-1", default)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That((await get.Run(FunctionTestResponses.Request(), "team", "project-1", "factory-1", default)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Create_MissingProject_ReturnsBadRequest()
    {
        await using var context = new DatabaseContext(Options());
        var registry = new FactoryRegistry(new EfFactoryRepository(context), new EfProjectRepository(context));

        var response = await new CreateFactory(registry).Run(
            FunctionTestResponses.Request("{\"id\":\"factory-1\",\"organisationId\":\"team\",\"projectId\":\"missing\",\"name\":\"Factory\"}"), default);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Update_NullProjectId_ReturnsBadRequest()
    {
        await using var context = new DatabaseContext(Options());
        var registry = new FactoryRegistry(new EfFactoryRepository(context), new EfProjectRepository(context));

        var response = await new UpdateFactory(registry).Run(
            FunctionTestResponses.Request("{\"id\":\"factory-1\",\"organisationId\":\"team\",\"projectId\":null,\"name\":\"Factory\"}"),
            "team", "project-1", "factory-1", default);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public void CosmosModel_Factory_UsesProjectPartitionKeyAndProjectReference()
    {
        using var context = new DatabaseContext(new DbContextOptionsBuilder<DatabaseContext>()
            .UseCosmos("https://localhost:8081", Convert.ToBase64String(new byte[64]), "test").Options);
        var entity = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Factory))!;

        Assert.Multiple(() =>
        {
            Assert.That(entity.GetContainer(), Is.EqualTo("Factories"));
            Assert.That(entity.GetPartitionKeyPropertyNames(), Is.EqualTo(new[] { nameof(Factory.ProjectId) }));
            Assert.That(entity.FindPrimaryKey()!.Properties.Select(property => property.Name),
                Is.EqualTo(new[] { nameof(Factory.ProjectId), nameof(Factory.OrganisationId), nameof(Factory.Id) }));
            Assert.That(entity.FindProperty(nameof(Factory.Id))!.GetJsonPropertyName(), Is.EqualTo("id"));
            Assert.That(entity.FindProperty(nameof(Factory.ProjectId))!.GetJsonPropertyName(), Is.EqualTo(nameof(Factory.ProjectId)));
        });
    }

    private static DbContextOptions<DatabaseContext> Options() =>
        new DbContextOptionsBuilder<DatabaseContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
}
