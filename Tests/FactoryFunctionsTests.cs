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
        Assert.That(factoryId, Does.Match("\\A[A-Za-z0-9]{8}\\z"));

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

        Assert.That(await registry.FindAsync("project-1", factoryId, default), Is.Not.Null);
        Assert.That((await get.Run(FunctionTestResponses.Request(), "project-1", factoryId, default)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var changed = $"{{\"id\":\"{factoryId}\",\"projectId\":\"project-1\",\"name\":\"Factory Next\"}}";
        Assert.That((await update.Run(FunctionTestResponses.Request(changed), "project-1", factoryId, default)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await delete.Run(FunctionTestResponses.Request(), "project-1", factoryId, default)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That((await get.Run(FunctionTestResponses.Request(), "project-1", factoryId, default)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Create_RepeatedRequestedFactoryId_GeneratesDistinctIds()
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

        var firstResponse = await create.Run(FunctionTestResponses.Request(first), "project-1", default);
        var secondResponse = await create.Run(FunctionTestResponses.Request(duplicate), "project-2", default);
        Assert.That(firstResponse.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That(secondResponse.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        using var firstDocument = FunctionTestResponses.ReadJson(firstResponse);
        using var secondDocument = FunctionTestResponses.ReadJson(secondResponse);
        var firstId = firstDocument.RootElement.GetProperty("id").GetString();
        var secondId = secondDocument.RootElement.GetProperty("id").GetString();
        Assert.That(firstId, Does.Match("\\A[A-Za-z0-9]{8}\\z"));
        Assert.That(secondId, Does.Match("\\A[A-Za-z0-9]{8}\\z"));
        Assert.That(secondId, Is.Not.EqualTo(firstId));
    }

    [Test]
    public async Task Update_ExistingLongFactoryId_RemainsSupported()
    {
        const string existingId = "0123456789abcdef0123456789abcdef";
        await using var context = NewContext();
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
        context.Factories.Add(new Factory
        {
            Id = existingId,
            OrganisationId = "team",
            ProjectId = "project-1",
            Name = "Existing Factory"
        });
        await context.SaveChangesAsync();
        var registry = new FactoryRegistry(new EfFactoryRepository(context), new EfProjectRepository(context));
        var update = new UpdateFactory(registry);

        var response = await update.Run(FunctionTestResponses.Request(
            $"{{\"id\":\"{existingId}\",\"projectId\":\"project-1\",\"name\":\"Updated Factory\"}}"),
            "project-1", existingId, default);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await registry.FindAsync("project-1", existingId, default))?.Name, Is.EqualTo("Updated Factory"));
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

        string staleFactoryId;
        await using (var factoryContext = NewContext())
        {
            var factories = new FactoryRegistry(new EfFactoryRepository(factoryContext), new EfProjectRepository(factoryContext));
            var staleFactory = new Factory
            {
                Id = "stale-factory",
                OrganisationId = "team",
                ProjectId = "project-1",
                Name = "Original Factory"
            };
            Assert.That(await factories.TryCreateAsync(staleFactory, default), Is.True);
            staleFactoryId = staleFactory.Id;
        }

        await using (var projectContext = NewContext())
        {
            var projects = new Services.Projects.ProjectRegistry(new EfProjectRepository(projectContext), new Services.Organisations.EfOrganisationRepository(projectContext));
            Assert.That(await projects.TryDeleteAsync("project-1", default), Is.True);
            projectContext.Projects.Add(new Project
            {
                Id = "project-1",
                OrganisationId = "other",
                AzureDevOpsProjectName = "Reused Project"
            });
            await projectContext.SaveChangesAsync();
        }

        await using var updateContext = NewContext();
        var registry = new FactoryRegistry(new EfFactoryRepository(updateContext), new EfProjectRepository(updateContext));
        var update = new UpdateFactory(registry);
        var response = await update.Run(FunctionTestResponses.Request(
            $"{{\"id\":\"{staleFactoryId}\",\"organisationId\":\"other\",\"projectId\":\"project-1\",\"name\":\"Overwritten Factory\"}}"),
            "project-1", staleFactoryId, default);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That((await new EfFactoryRepository(updateContext).FindAsync("team", "project-1", staleFactoryId, default))?.Name,
            Is.EqualTo("Original Factory"));
    }

    [Test]
    public async Task Project_RepeatedRequestedId_GeneratesDistinctIds()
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

        var first = await create.Run(FunctionTestResponses.Request(
            "{\"id\":\"project-1\",\"organisationId\":\"team\",\"azureDevOpsProjectName\":\"Project\"}"), default);
        var second = await create.Run(FunctionTestResponses.Request(
            "{\"id\":\"project-1\",\"organisationId\":\"other\",\"azureDevOpsProjectName\":\"Other Project\"}"), default);
        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        using var firstDocument = FunctionTestResponses.ReadJson(first);
        using var secondDocument = FunctionTestResponses.ReadJson(second);
        var firstId = firstDocument.RootElement.GetProperty("id").GetString()!;
        var secondId = secondDocument.RootElement.GetProperty("id").GetString()!;
        Assert.That(firstId, Does.Match("\\A[A-Za-z0-9]{8}\\z"));
        Assert.That(secondId, Does.Match("\\A[A-Za-z0-9]{8}\\z"));
        Assert.That(secondId, Is.Not.EqualTo(firstId));

        var get = new API.Functions.Projects.GetProject(registry);
        using var fetched = FunctionTestResponses.ReadJson(await get.Run(FunctionTestResponses.Request(), firstId, default));
        Assert.That(fetched.RootElement.GetProperty("organisationId").GetString(), Is.EqualTo("team"));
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
            "project-1", "factory-1", default);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }
}
