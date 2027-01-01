using System.Net;
using System.Text.Json;
using API.Functions.Agents;
using API.Functions.Factories;
using Microsoft.EntityFrameworkCore;
using NUnit.Framework;
using Services.Agents;
using Services.Database;
using Services.Factories;
using Services.Projects;
using Shared.Agents;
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
                Id = "team0001",
                AzureDevOpsOrganisationUrl = "https://dev.azure.com/team"
            });
            seed.Projects.Add(new Project
            {
                Id = "project1",
                OrganisationId = "team0001",
                AzureDevOpsProjectName = "Project"
            });
            seed.Organisations.Add(new Organisation
            {
                Id = "other001",
                AzureDevOpsOrganisationUrl = "https://dev.azure.com/other"
            });
            seed.Projects.Add(new Project
            {
                Id = "project2",
                OrganisationId = "other001",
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
        const string initial = "{\"organisationId\":\"team0001\",\"projectId\":\"project1\",\"name\":\"Factory\"}";

        var created = await create.Run(FunctionTestResponses.Request(initial), "project1", default);
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        using var createdDocument = FunctionTestResponses.ReadJson(created);
        var factoryId = createdDocument.RootElement.GetProperty("id").GetString()!;
        Assert.That(factoryId, Does.Match("\\A[A-Za-z0-9]{8}\\z"));

        var secondCreated = await create.Run(FunctionTestResponses.Request(
            "{\"organisationId\":\"other001\",\"projectId\":\"project2\",\"name\":\"Other Factory\"}"), "project2", default);
        Assert.That(secondCreated.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        using var secondDocument = FunctionTestResponses.ReadJson(secondCreated);
        var secondFactoryId = secondDocument.RootElement.GetProperty("id").GetString()!;

        var roster = await new EfAgentRepository(context).ListAsync(factoryId, default);
        Assert.That(roster, Is.Empty);

        var rosterRegistry = new FactoryAgentRegistry(new EfAgentRepository(context), new EfFactoryRepository(context));
        using (var listedRoster = FunctionTestResponses.ReadJson(await new ListFactoryAgents(rosterRegistry)
                   .Run(FunctionTestResponses.Request(), factoryId, default)))
        {
            Assert.That(listedRoster.RootElement.GetArrayLength(), Is.Zero);
        }

        using (var otherRoster = FunctionTestResponses.ReadJson(await new ListFactoryAgents(rosterRegistry)
                   .Run(FunctionTestResponses.Request(), secondFactoryId, default)))
        {
            Assert.That(otherRoster.RootElement.GetArrayLength(), Is.Zero);
        }

        var container = client!.GetContainer(databaseName, "Factories");
        using (var stored = await container.ReadItemStreamAsync(factoryId, new Microsoft.Azure.Cosmos.PartitionKey("project1")))
        using (var document = await JsonDocument.ParseAsync(stored.Content))
        {
            Assert.That(stored.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(document.RootElement.GetProperty(nameof(Factory.ProjectId)).GetString(), Is.EqualTo("project1"));
            Assert.That(document.RootElement.GetProperty(nameof(Factory.OrganisationId)).GetString(), Is.EqualTo("team0001"));
        }

        using (var listed = FunctionTestResponses.ReadJson(await list.Run(FunctionTestResponses.Request(), "project1", default)))
        {
            Assert.That(listed.RootElement.GetArrayLength(), Is.EqualTo(1));
            Assert.That(listed.RootElement[0].GetProperty("projectId").GetString(), Is.EqualTo("project1"));
            Assert.That(listed.RootElement[0].GetProperty("organisationId").GetString(), Is.EqualTo("team0001"));
        }

        Assert.That(await registry.FindAsync("project1", factoryId, default), Is.Not.Null);
        Assert.That((await get.Run(FunctionTestResponses.Request(), "project1", factoryId, default)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var changed = $"{{\"id\":\"{factoryId}\",\"projectId\":\"project1\",\"name\":\"Factory Next\"}}";
        Assert.That((await update.Run(FunctionTestResponses.Request(changed), "project1", factoryId, default)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await delete.Run(FunctionTestResponses.Request(), "project1", factoryId, default)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That((await get.Run(FunctionTestResponses.Request(), "project1", factoryId, default)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Create_RepeatedRequestedFactoryId_GeneratesDistinctIds()
    {
        await using (var seed = NewContext())
        {
            seed.Organisations.AddRange(new Organisation
            {
                Id = "team0001",
                AzureDevOpsOrganisationUrl = "https://dev.azure.com/team"
            }, new Organisation
            {
                Id = "other001",
                AzureDevOpsOrganisationUrl = "https://dev.azure.com/other"
            });
            seed.Projects.AddRange(new Project
            {
                Id = "project1",
                OrganisationId = "team0001",
                AzureDevOpsProjectName = "Project"
            }, new Project
            {
                Id = "project2",
                OrganisationId = "other001",
                AzureDevOpsProjectName = "Other Project"
            });
            await seed.SaveChangesAsync();
        }

        await using var context = NewContext();
        var registry = new FactoryRegistry(new EfFactoryRepository(context), new EfProjectRepository(context));
        var create = new CreateFactory(registry);
        const string first = "{\"id\":\"client01\",\"organisationId\":\"team0001\",\"projectId\":\"project1\",\"name\":\"Factory\"}";
        const string duplicate = "{\"id\":\"client01\",\"organisationId\":\"other001\",\"projectId\":\"project2\",\"name\":\"Other Factory\"}";

        var firstResponse = await create.Run(FunctionTestResponses.Request(first), "project1", default);
        var secondResponse = await create.Run(FunctionTestResponses.Request(duplicate), "project2", default);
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
            Id = "team0001",
            AzureDevOpsOrganisationUrl = "https://dev.azure.com/team"
        });
        context.Projects.Add(new Project
        {
            Id = "project1",
            OrganisationId = "team0001",
            AzureDevOpsProjectName = "Project"
        });
        context.Factories.Add(new Factory
        {
            Id = existingId,
            OrganisationId = "team0001",
            ProjectId = "project1",
            Name = "Existing Factory"
        });
        await context.SaveChangesAsync();
        var registry = new FactoryRegistry(new EfFactoryRepository(context), new EfProjectRepository(context));
        var update = new UpdateFactory(registry);

        var response = await update.Run(FunctionTestResponses.Request(
            $"{{\"id\":\"{existingId}\",\"projectId\":\"project1\",\"name\":\"Updated Factory\"}}"),
            "project1", existingId, default);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await registry.FindAsync("project1", existingId, default))?.Name, Is.EqualTo("Updated Factory"));
    }

    [Test]
    public async Task Update_ReusedProjectIdAcrossOrganisations_DoesNotChangeStoredFactory()
    {
        await using (var seed = NewContext())
        {
            seed.Organisations.AddRange(new Organisation
            {
                Id = "team0001",
                AzureDevOpsOrganisationUrl = "https://dev.azure.com/team"
            }, new Organisation
            {
                Id = "other001",
                AzureDevOpsOrganisationUrl = "https://dev.azure.com/other"
            });
            seed.Projects.Add(new Project
            {
                Id = "project1",
                OrganisationId = "team0001",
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
                Id = "stale001",
                OrganisationId = "team0001",
                ProjectId = "project1",
                Name = "Original Factory"
            };
            Assert.That(await factories.TryCreateAsync(staleFactory, default), Is.True);
            staleFactoryId = staleFactory.Id;
        }

        await using (var projectContext = NewContext())
        {
            var projects = new Services.Projects.ProjectRegistry(new EfProjectRepository(projectContext), new Services.Organisations.EfOrganisationRepository(projectContext));
            Assert.That(await projects.TryDeleteAsync("project1", default), Is.True);
            projectContext.Projects.Add(new Project
            {
                Id = "project1",
                OrganisationId = "other001",
                AzureDevOpsProjectName = "Reused Project"
            });
            await projectContext.SaveChangesAsync();
        }

        await using var updateContext = NewContext();
        var registry = new FactoryRegistry(new EfFactoryRepository(updateContext), new EfProjectRepository(updateContext));
        var update = new UpdateFactory(registry);
        var response = await update.Run(FunctionTestResponses.Request(
            $"{{\"id\":\"{staleFactoryId}\",\"organisationId\":\"other001\",\"projectId\":\"project1\",\"name\":\"Overwritten Factory\"}}"),
            "project1", staleFactoryId, default);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That((await new EfFactoryRepository(updateContext).FindAsync("team0001", "project1", staleFactoryId, default))?.Name,
            Is.EqualTo("Original Factory"));
    }

    [Test]
    public async Task Project_RepeatedRequestedId_GeneratesDistinctIds()
    {
        await using (var seed = NewContext())
        {
            seed.Organisations.AddRange(new Organisation
            {
                Id = "team0001",
                AzureDevOpsOrganisationUrl = "https://dev.azure.com/team"
            }, new Organisation
            {
                Id = "other001",
                AzureDevOpsOrganisationUrl = "https://dev.azure.com/other"
            });
            await seed.SaveChangesAsync();
        }

        await using var context = NewContext();
        var registry = new Services.Projects.ProjectRegistry(new EfProjectRepository(context), new Services.Organisations.EfOrganisationRepository(context));
        var create = new API.Functions.Projects.CreateProject(registry);

        var first = await create.Run(FunctionTestResponses.Request(
            "{\"id\":\"project1\",\"organisationId\":\"team0001\",\"azureDevOpsProjectName\":\"Project\"}"), default);
        var second = await create.Run(FunctionTestResponses.Request(
            "{\"id\":\"project1\",\"organisationId\":\"other001\",\"azureDevOpsProjectName\":\"Other Project\"}"), default);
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
        Assert.That(fetched.RootElement.GetProperty("organisationId").GetString(), Is.EqualTo("team0001"));
    }

    [Test]
    public async Task Create_MissingProject_ReturnsBadRequest()
    {
        await using var context = NewContext();
        var registry = new FactoryRegistry(new EfFactoryRepository(context), new EfProjectRepository(context));

        var response = await new CreateFactory(registry).Run(
            FunctionTestResponses.Request("{\"id\":\"factory1\",\"organisationId\":\"team0001\",\"projectId\":\"missing1\",\"name\":\"Factory\"}"),
            "missing1", default);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Update_NullProjectId_ReturnsBadRequest()
    {
        await using var context = NewContext();
        var registry = new FactoryRegistry(new EfFactoryRepository(context), new EfProjectRepository(context));

        var response = await new UpdateFactory(registry).Run(
            FunctionTestResponses.Request("{\"id\":\"factory1\",\"organisationId\":\"team0001\",\"projectId\":null,\"name\":\"Factory\"}"),
            "project1", "factory1", default);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }
}
