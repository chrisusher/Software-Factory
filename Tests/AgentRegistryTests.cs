using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using API.Functions.Agents;
using Microsoft.Azure.Cosmos;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Moq;
using NUnit.Framework;
using Services.Agents;
using Services.Database;
using Shared.Agents;
using Shared.Interfaces;

namespace Tests;

public sealed partial class CosmosIntegrationTests
{
    private const string AgentDefinitionJson = """
        {
          "id": "reviewer",
          "description": "Review the changes",
          "instructions": "Inspect the diff.\nCheck the tests.",
          "workspaceAccessMode": "read-only",
          "allowedHandoffTargets": ["implementer"]
        }
        """;

    [Test]
    public async Task List_StoredDefinitions_ReturnsBuiltInsAndStoredDefinitions()
    {
        var store = new MemoryInstructionsStore();
        var customAgentId = string.Empty;
        await using (var context = NewContext())
        {
            var functions = CreateFunctions(context, store);
            var created = await functions.Create(CreateRequest(AgentDefinitionJson), default);
            Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            using var body = ReadJson(created);
            customAgentId = body.RootElement.GetProperty("id").GetString()!;
            Assert.That(customAgentId, Does.Match("\\A[a-z0-9]{8}\\z"));
            Assert.That(customAgentId, Is.Not.EqualTo("reviewer"));
            var saved = await context.AgentDefinitions.SingleAsync();
            Assert.That(saved.Instructions, Is.Empty);
            Assert.That(saved.Id, Is.EqualTo(customAgentId));
            Assert.That(saved.InstructionsBlobPath, Does.StartWith($"{customAgentId}/"));
            Assert.That(store.Items[saved.InstructionsBlobPath!], Is.EqualTo("Inspect the diff.\nCheck the tests."));

            var payload = JsonNode.Parse(AgentDefinitionJson)!.AsObject();
            payload["id"] = "qa";
            payload["allowedHandoffTargets"] = new JsonArray("implementer");
            var second = await functions.Create(CreateRequest(payload.ToJsonString()), default);
            Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            using var secondBody = ReadJson(second);
            Assert.That(secondBody.RootElement.GetProperty("id").GetString(), Does.Match("\\A[a-z0-9]{8}\\z"));
            Assert.That(secondBody.RootElement.GetProperty("id").GetString(), Is.Not.EqualTo("qa"));
            Assert.That(secondBody.RootElement.GetProperty("id").GetString(), Is.Not.EqualTo(customAgentId));
        }

        await using var readContext = NewContext();
        var response = await CreateFunctions(readContext, store).List(CreateRequest(), default);
        using var document = ReadJson(response);
        var agents = document.RootElement.EnumerateArray().ToDictionary(agent => agent.GetProperty("id").GetString()!);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(agents.Keys.Count, Is.EqualTo(4));
            Assert.That(agents["planner"].GetProperty("workspaceAccessMode").GetString(), Is.EqualTo("read-only"));
            Assert.That(agents["planner"].GetProperty("allowedHandoffTargets")[0].GetString(), Is.EqualTo("implementer"));
            Assert.That(agents["implementer"].GetProperty("workspaceAccessMode").GetString(), Is.EqualTo("workspace-write"));
            Assert.That(agents["implementer"].GetProperty("allowedHandoffTargets").GetArrayLength(), Is.Zero);
            var customAgent = agents[customAgentId];
            Assert.That(customAgent.GetProperty("id").GetString(), Does.Match("\\A[a-z0-9]{8}\\z"));
            Assert.That(customAgent.GetProperty("instructions").GetString(), Is.EqualTo("Inspect the diff.\nCheck the tests."));
            Assert.That(customAgent.GetProperty("workspaceAccessMode").GetString(), Is.EqualTo("read-only"));
            Assert.That(customAgent.GetProperty("allowedHandoffTargets")[0].GetString(), Is.EqualTo("implementer"));
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public async Task List_MissingBlobPath_RejectsStoredAgent(string? blobPath)
    {
        await using var context = NewContext();
        context.AgentDefinitions.Add(new AgentDefinition
        {
            Id = "reviewer",
            Description = "Review changes",
            Instructions = "Inline instructions are not used",
            InstructionsBlobPath = blobPath,
            WorkspaceAccessMode = AgentDefinition.ReadOnly
        });
        await context.SaveChangesAsync();
        var error = Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await CreateFunctions(context).List(CreateRequest(), default));
        Assert.That(error!.Message, Does.Contain("reviewer").And.Contain("instructions blob path"));
    }

    [Test]
    public async Task Create_BlobUploadFails_DoesNotSaveDocument()
    {
        await using var context = NewContext();
        var store = new Mock<IAgentInstructionsStore>();
        store.Setup(x => x.WriteAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("Storage unavailable"));
        Assert.ThrowsAsync<IOException>(async () => await CreateFunctions(context, store.Object).Create(CreateRequest(AgentDefinitionJson), default));
        Assert.That(await context.AgentDefinitions.CountAsync(), Is.Zero);
    }

    [TestCase("description", "\"\"", "Description and instructions")]
    [TestCase("instructions", "\"   \"", "Description and instructions")]
    [TestCase("workspaceAccessMode", "\"full-access\"", "Workspace access mode")]
    [TestCase("allowedHandoffTargets", "null", "array of valid agent IDs")]
    [TestCase("allowedHandoffTargets", "[null]", "array of valid agent IDs")]
    [TestCase("allowedHandoffTargets", "[\"implementer\", \"implementer\"]", "must be unique")]
    [TestCase("allowedHandoffTargets", "[\"missing\"]", "Unknown handoff target 'missing'")]
    public async Task Create_InvalidDefinitions_ReturnsBadRequest(string property, string value, string error)
    {
        await using var context = NewContext();
        var payload = JsonNode.Parse(AgentDefinitionJson)!.AsObject();
        payload[property] = JsonNode.Parse(value);
        var response = await CreateFunctions(context).Create(CreateRequest(payload.ToJsonString()), default);
        using var body = ReadJson(response);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(body.RootElement.GetProperty("error").GetString(), Does.Contain(error));
        });
        Assert.That(await context.AgentDefinitions.CountAsync(), Is.Zero);
    }

    [TestCase("{")]
    [TestCase("null")]
    [TestCase("{}")]
    public async Task Create_InvalidBodies_ReturnsBadRequest(string body)
    {
        await using var context = NewContext();
        var response = await CreateFunctions(context).Create(CreateRequest(body), default);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await context.AgentDefinitions.CountAsync(), Is.Zero);
    }

    public async Task Create_RepeatedRequestedIds_GeneratesDistinctIds()
    {
        await using var context = NewContext();
        var functions = CreateFunctions(context);
        var created = await functions.Create(CreateRequest(AgentDefinitionJson), default);
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var second = await functions.Create(CreateRequest(AgentDefinitionJson), default);
        Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        using var firstBody = ReadJson(created);
        using var secondBody = ReadJson(second);
        Assert.That(secondBody.RootElement.GetProperty("id").GetString(), Does.Match("\\A[a-z0-9]{8}\\z"));
        Assert.That(secondBody.RootElement.GetProperty("id").GetString(), Is.Not.EqualTo(firstBody.RootElement.GetProperty("id").GetString()));
        Assert.That(await context.AgentDefinitions.CountAsync(), Is.EqualTo(2));
    }

    [Test]
    public async Task Create_ConcurrentCosmosInsertConflict_ReturnsConflict()
    {
        await using var context = NewContext(new ConflictingInsert());
        var store = new MemoryInstructionsStore();
        var response = await CreateFunctions(context, store).Create(CreateRequest(AgentDefinitionJson), default);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(context.ChangeTracker.Entries<AgentDefinition>(), Is.Empty);
        Assert.That(store.Items, Is.Empty);
    }

    [TestCase(nameof(AgentRegistryFunctions.List), "ListAgents", "get")]
    [TestCase(nameof(AgentRegistryFunctions.Create), "CreateAgent", "post")]
    public void ListAndCreate_FunctionTriggers_RequireFunctionAuthorization(string methodName, string functionName, string httpMethod)
    {
        var method = typeof(AgentRegistryFunctions).GetMethod(methodName)!;
        var function = method.GetCustomAttribute<FunctionAttribute>()!;
        var trigger = method.GetParameters()[0].GetCustomAttribute<HttpTriggerAttribute>()!;
        Assert.Multiple(() =>
        {
            Assert.That(function.Name, Is.EqualTo(functionName));
            Assert.That(trigger.AuthLevel, Is.EqualTo(AuthorizationLevel.Function));
            Assert.That(trigger.Route, Is.EqualTo("agents"));
            Assert.That(trigger.Methods, Is.EqualTo(new[] { httpMethod }));
        });
    }

    [Test]
    public void OnModelCreating_AgentDefinition_UsesIdAsDocumentAndPartitionKey()
    {
        var options = new DbContextOptionsBuilder<DatabaseContext>()
            .UseCosmos("https://localhost:8081", Convert.ToBase64String(new byte[64]), "test")
            .Options;
        using var context = new DatabaseContext(options);
        var agent = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AgentDefinition))!;
        Assert.Multiple(() =>
        {
            Assert.That(agent.GetContainer(), Is.EqualTo("AgentDefinitions"));
            Assert.That(agent.GetPartitionKeyPropertyNames(), Is.EqualTo(new[] { nameof(AgentDefinition.Id) }));
            Assert.That(agent.FindProperty(nameof(AgentDefinition.Id))!.GetJsonPropertyName(), Is.EqualTo("id"));
            Assert.That(agent.FindProperty(nameof(AgentDefinition.InstructionsBlobPath))!.GetJsonPropertyName(), Is.EqualTo("InstructionsBlobPath"));
            Assert.That(agent.FindProperty(nameof(AgentDefinition.Instructions)), Is.Null);
            Assert.That(agent.FindProperty(nameof(AgentDefinition.AllowedHandoffTargets))!.GetElementType()!.ClrType, Is.EqualTo(typeof(string)));
        });
    }

    private static AgentRegistryFunctions CreateFunctions(DatabaseContext context, IAgentInstructionsStore? store = null) =>
        new(new AgentRegistry(new EfAgentDefinitionRepository(context), store ?? new MemoryInstructionsStore()));

    private sealed class MemoryInstructionsStore : IAgentInstructionsStore
    {
        public Dictionary<string, string> Items { get; } = new();

        public Task WriteAsync(string path, string instructions, CancellationToken cancellationToken)
        {
            Items.Add(path, instructions);

            return Task.CompletedTask;
        }

        public Task<string> ReadAsync(string path, CancellationToken cancellationToken) => Task.FromResult(Items[path]);

        public Task DeleteAsync(string path, CancellationToken cancellationToken)
        {
            Items.Remove(path);

            return Task.CompletedTask;
        }
    }

    private static HttpRequestData CreateRequest(string body = "")
    {
        var context = Mock.Of<FunctionContext>();
        var response = new Mock<HttpResponseData>(context);
        response.SetupAllProperties();
        response.Object.Body = new MemoryStream();
        response.Object.Headers = new HttpHeadersCollection();

        var request = new Mock<HttpRequestData>(context);
        request.SetupGet(r => r.Body).Returns(new MemoryStream(Encoding.UTF8.GetBytes(body)));
        request.Setup(r => r.CreateResponse()).Returns(response.Object);

        return request.Object;
    }

    private static JsonDocument ReadJson(HttpResponseData response)
    {
        response.Body.Position = 0;

        return JsonDocument.Parse(response.Body);
    }

    private sealed class ConflictingInsert : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            throw new DbUpdateException("Duplicate agent", new CosmosException("Conflict", HttpStatusCode.Conflict, 0, "test", 0));
    }
}
