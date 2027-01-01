using System.Net;
using System.Reflection;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Azure.Cosmos;
using NUnit.Framework;
using API.Functions.Agents;
using Services.Agents;
using Services.Database;
using Services.Factories;
using Shared.Factories;
using Shared.Agents;

namespace Tests;

public sealed partial class CosmosIntegrationTests
{
    [Test]
    public void ListFactoryAgents_UsesFactoryOwnedRoute()
    {
        var method = typeof(ListFactoryAgents).GetMethod(nameof(ListFactoryAgents.Run))!;
        var trigger = method.GetParameters()[0].GetCustomAttribute<HttpTriggerAttribute>()!;

        Assert.That(trigger.Route, Is.EqualTo("factories/{factoryId}/agents"));
    }

    [Test]
    public async Task Crud_ValidFactoryAgent_PersistsAndUsesFactoryScopedRoutes()
    {
        await using var context = NewContext();
        context.Factories.Add(new Factory
        {
            Id = "factory1",
            ProjectId = "project1",
            OrganisationId = "team0001",
            Name = "Factory"
        });
        await context.SaveChangesAsync();
        var registry = new FactoryAgentRegistry(new EfAgentRepository(context), new EfFactoryRepository(context));
        var create = new CreateFactoryAgent(registry);
        var list = new ListFactoryAgents(registry);
        var get = new GetFactoryAgent(registry);
        var update = new UpdateFactoryAgent(registry);
        var delete = new DeleteFactoryAgent(registry);

        var created = await create.Run(FunctionTestResponses.Request("{\"definitionId\":\"planner\",\"factoryId\":\"factory1\",\"name\":\"Builder\"}"), "factory1", default);
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        using var createdJson = FunctionTestResponses.ReadJson(created);
        var id = createdJson.RootElement.GetProperty("id").GetString()!;
        Assert.That(id, Does.Match("\\A[A-Za-z0-9]{8}\\z"));

        var container = client!.GetContainer(databaseName, "Agents");
        using (var stored = await container.ReadItemStreamAsync(id, new PartitionKey("factory1")))
        using (var document = await JsonDocument.ParseAsync(stored.Content))
        {
            Assert.That(stored.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(document.RootElement.GetProperty("FactoryId").GetString(), Is.EqualTo("factory1"));
            Assert.That(document.RootElement.GetProperty("DefinitionId").GetString(), Is.EqualTo("planner"));
            Assert.That(document.RootElement.GetProperty("Name").GetString(), Is.EqualTo("Builder"));
        }

        using (var listed = FunctionTestResponses.ReadJson(await list.Run(FunctionTestResponses.Request(), "factory1", default)))
        {
            Assert.That(listed.RootElement.GetArrayLength(), Is.EqualTo(1));
            Assert.That(listed.RootElement[0].GetProperty("factoryId").GetString(), Is.EqualTo("factory1"));
        }

        Assert.That((await list.Run(FunctionTestResponses.Request(), "missing1", default)).StatusCode,
            Is.EqualTo(HttpStatusCode.NotFound));

        Assert.That((await get.Run(FunctionTestResponses.Request(), "factory1", id, default)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var changed = $"{{\"id\":\"{id}\",\"factoryId\":\"factory1\",\"name\":\"Builder Next\"}}";
        Assert.That((await update.Run(FunctionTestResponses.Request(changed), "factory1", id, default)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using (var stored = await container.ReadItemStreamAsync(id, new PartitionKey("factory1")))
        using (var document = await JsonDocument.ParseAsync(stored.Content))
        {
            Assert.That(document.RootElement.GetProperty("Name").GetString(), Is.EqualTo("Builder Next"));
        }

        Assert.That((await update.Run(FunctionTestResponses.Request($"{{\"id\":\"{id}\",\"factoryId\":\"other\",\"name\":\"Wrong owner\"}}"), "factory1", id, default)).StatusCode,
            Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await delete.Run(FunctionTestResponses.Request(), "factory1", id, default)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That((await get.Run(FunctionTestResponses.Request(), "factory1", id, default)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [TestCase("{\"factoryId\":null,\"name\":\"Builder\"}")]
    [TestCase("{\"factoryId\":\"factory1\",\"name\":null}")]
    public async Task Create_ExplicitNullRequiredField_ReturnsBadRequest(string body)
    {
        await using var context = NewContext();
        var registry = new FactoryAgentRegistry(new EfAgentRepository(context), new EfFactoryRepository(context));
        var response = await new CreateFactoryAgent(registry).Run(FunctionTestResponses.Request(body), "factory1", default);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

}
