using System.Net;
using System.Text.Json;
using API.Functions.Factories;
using Microsoft.EntityFrameworkCore;
using NUnit.Framework;
using Services.Database;
using Services.Factories;
using Services.Projects;
using Shared.Factories;
using Shared.Organisations;
using Shared.Projects;

namespace Tests;

public sealed partial class CosmosIntegrationTests
{
    [Test]
    public async Task Crud_ValidFactory_PersistsProjectReferenceInProjectPartition()
    {
        await using (var seed = NewContext())
        {
            seed.Organisations.Add(new Organisation
            {
                Id = "team",
                AzureDevOpsOrganisationUrl = "https://dev.azure.com/team"
            });
            seed.Projects.Add(new Project
            {
                Id = "project-1",
                OrganisationId = "team",
                AzureDevOpsProjectName = "Project"
            });
            seed.Organisations.Add(new Organisation
            {
                Id = "other",
                AzureDevOpsOrganisationUrl = "https://dev.azure.com/other"
            });
            seed.Projects.Add(new Project
            {
                Id = "project-2",
                OrganisationId = "other",
                AzureDevOpsProjectName = "Other Project"
            });
            await seed.SaveChangesAsync();
        }

        await using var context = NewContext();
        var registry = new FactoryRegistry(new EfFactoryRepository(context), new EfProjectRepository(context));
        var create = new CreateFactory(registry);
        var list = new ListFactories(registry);
        var get = new GetFactory(registry);
        var update = new UpdateFactory(registry);
        var delete = new DeleteFactory(registry);
        const string initial = "{\"organisationId\":\"team\",\"projectId\":\"project-1\",\"name\":\"Factory\"}";

        var created = await create.Run(FunctionTestResponses.Request(initial), "project-1", default);
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        using var createdDocument = FunctionTestResponses.ReadJson(created);
        var factoryId = createdDocument.RootElement.GetProperty("id").GetString()!;
        Assert.That(Guid.TryParseExact(factoryId, "N", out _), Is.True);

        var container = client!.GetContainer(databaseName, "Factories");
        using (var stored = await container.ReadItemStreamAsync(factoryId, new Microsoft.Azure.Cosmos.PartitionKey("project-1")))
        using (var document = await JsonDocument.ParseAsync(stored.Content))
        {
            Assert.That(stored.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(document.RootElement.GetProperty(nameof(Factory.ProjectId)).GetString(), Is.EqualTo("project-1"));
            Assert.That(document.RootElement.GetProperty(nameof(Factory.OrganisationId)).GetString(), Is.EqualTo("team"));
        }

        using (var listed = FunctionTestResponses.ReadJson(await list.Run(FunctionTestResponses.Request(), "project-1", default)))
        {
            Assert.That(listed.RootElement.GetArrayLength(), Is.EqualTo(1));
            Assert.That(listed.RootElement[0].GetProperty("projectId").GetString(), Is.EqualTo("project-1"));
            Assert.That(listed.RootElement[0].GetProperty("organisationId").GetString(), Is.EqualTo("team"));
        }

        Assert.That(await registry.FindAsync("team", "project-1", factoryId, default), Is.Not.Null);
        Assert.That((await get.Run(FunctionTestResponses.Request(), "project-1", "team", factoryId, default)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var changed = $"{{\"id\":\"{factoryId}\",\"organisationId\":\"team\",\"projectId\":\"project-1\",\"name\":\"Factory Next\"}}";
        Assert.That((await update.Run(FunctionTestResponses.Request(changed), "project-1", "team", factoryId, default)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await delete.Run(FunctionTestResponses.Request(), "project-1", "team", factoryId, default)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That((await get.Run(FunctionTestResponses.Request(), "project-1", "team", factoryId, default)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Create_DuplicateFactoryIdAcrossProjectPartitions_ReturnsConflict()
    {
        await using (var seed = NewContext())
        {
            seed.Organisations.AddRange(new Organisation
            {
                Id = "team",
                AzureDevOpsOrganisationUrl = "https://dev.azure.com/team"
            }, new Organisation
            {
                Id = "other",
                AzureDevOpsOrganisationUrl = "https://dev.azure.com/other"
            });
            seed.Projects.AddRange(new Project
            {
                Id = "project-1",
                OrganisationId = "team",
                AzureDevOpsProjectName = "Project"
            }, new Project
            {
                Id = "project-2",
                OrganisationId = "other",
                AzureDevOpsProjectName = "Other Project"
            });
            await seed.SaveChangesAsync();
        }

        await using var context = NewContext();
        var registry = new FactoryRegistry(new EfFactoryRepository(context), new EfProjectRepository(context));
        var create = new CreateFactory(registry);
        const string first = "{\"id\":\"duplicate-factory\",\"organisationId\":\"team\",\"projectId\":\"project-1\",\"name\":\"Factory\"}";
        const string duplicate = "{\"id\":\"duplicate-factory\",\"organisationId\":\"other\",\"projectId\":\"project-2\",\"name\":\"Other Factory\"}";

        Assert.That((await create.Run(FunctionTestResponses.Request(first), "project-1", default)).StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That((await create.Run(FunctionTestResponses.Request(duplicate), "project-2", default)).StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
    }

    [Test]
    public async Task Update_ReusedProjectIdAcrossOrganisations_DoesNotChangeStoredFactory()
    {
        await using (var seed = NewContext())
        {
            seed.Organisations.AddRange(new Organisation
            {
                Id = "team",
                AzureDevOpsOrganisationUrl = "https://dev.azure.com/team"
            }, new Organisation
            {
                Id = "other",
                AzureDevOpsOrganisationUrl = "https://dev.azure.com/other"
            });
            seed.Projects.Add(new Project
            {
                Id = "project-1",
                OrganisationId = "team",
                AzureDevOpsProjectName = "Project"
            });
            await seed.SaveChangesAsync();
        }

        await using (var factoryContext = NewContext())
        {
            var factories = new FactoryRegistry(new EfFactoryRepository(factoryContext), new EfProjectRepository(factoryContext));
            Assert.That(await factories.TryCreateAsync(new Factory
            {
                Id = "stale-factory",
                OrganisationId = "team",
                ProjectId = "project-1",
                Name = "Original Factory"
            }, default), Is.True);
        }

        await using (var projectContext = NewContext())
        {
            var projects = new Services.Projects.ProjectRegistry(new EfProjectRepository(projectContext), new Services.Organisations.EfOrganisationRepository(projectContext));
            Assert.That(await projects.TryDeleteAsync("team", "project-1", default), Is.True);
            Assert.That(await projects.TryCreateAsync(new Project
            {
                Id = "project-1",
                OrganisationId = "other",
                AzureDevOpsProjectName = "Reused Project"
            }, default), Is.True);
        }

        await using var updateContext = NewContext();
        var registry = new FactoryRegistry(new EfFactoryRepository(updateContext), new EfProjectRepository(updateContext));
        var update = new UpdateFactory(registry);
        var response = await update.Run(FunctionTestResponses.Request(
            "{\"id\":\"stale-factory\",\"organisationId\":\"other\",\"projectId\":\"project-1\",\"name\":\"Overwritten Factory\"}"),
            "project-1", "other", "stale-factory", default);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That((await registry.FindAsync("team", "project-1", "stale-factory", default))?.Name, Is.EqualTo("Original Factory"));
    }

    [Test]
    public async Task Project_DuplicateIdAcrossOrganisations_ReturnsConflict()
    {
        await using (var seed = NewContext())
        {
            seed.Organisations.AddRange(new Organisation
            {
                Id = "team",
                AzureDevOpsOrganisationUrl = "https://dev.azure.com/team"
            }, new Organisation
            {
                Id = "other",
                AzureDevOpsOrganisationUrl = "https://dev.azure.com/other"
            });
            await seed.SaveChangesAsync();
        }

        await using var context = NewContext();
        var registry = new Services.Projects.ProjectRegistry(new EfProjectRepository(context), new Services.Organisations.EfOrganisationRepository(context));
        var create = new API.Functions.Projects.CreateProject(registry);

        Assert.That((await create.Run(FunctionTestResponses.Request(
            "{\"id\":\"project-1\",\"organisationId\":\"team\",\"azureDevOpsProjectName\":\"Project\"}"), default)).StatusCode,
            Is.EqualTo(HttpStatusCode.Created));
        Assert.That((await create.Run(FunctionTestResponses.Request(
            "{\"id\":\"project-1\",\"organisationId\":\"other\",\"azureDevOpsProjectName\":\"Other Project\"}"), default)).StatusCode,
            Is.EqualTo(HttpStatusCode.Conflict));
    }

    [Test]
    public async Task Create_MissingProject_ReturnsBadRequest()
    {
        await using var context = NewContext();
        var registry = new FactoryRegistry(new EfFactoryRepository(context), new EfProjectRepository(context));

        var response = await new CreateFactory(registry).Run(
            FunctionTestResponses.Request("{\"id\":\"factory-1\",\"organisationId\":\"team\",\"projectId\":\"missing\",\"name\":\"Factory\"}"),
            "missing", default);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Update_NullProjectId_ReturnsBadRequest()
    {
        await using var context = NewContext();
        var registry = new FactoryRegistry(new EfFactoryRepository(context), new EfProjectRepository(context));

        var response = await new UpdateFactory(registry).Run(
            FunctionTestResponses.Request("{\"id\":\"factory-1\",\"organisationId\":\"team\",\"projectId\":null,\"name\":\"Factory\"}"),
            "project-1", "team", "factory-1", default);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }
}
