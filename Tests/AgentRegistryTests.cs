using System.Collections.Concurrent;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using API.Functions.Agents;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Moq;
using NUnit.Framework;
using Services.Agents;
using Services.Database;
using Shared.Agents;
using Shared.Identifiers;
using Shared.Interfaces;

namespace Tests;

[TestFixture]
public sealed class AgentRegistryTests
{
    private const string AgentDefinitionJson = """
        {
          "id": "reviewer",
          "name": "Review agent",
          "description": "Review the changes",
          "instructions": "Inspect the diff.\nCheck the tests.",
          "workspaceAccessMode": "read-only",
          "allowedHandoffTargets": ["implementer"]
        }
        """;

    [Test]
    public async Task List_ReturnsDefinitionsStoredInBlobRepository()
    {
        var repository = new MemoryAgentDefinitionRepository();
        repository.Items["implementer"] = Definition("implementer");
        var functions = CreateFunctions(repository);
        var created = await functions.Create(CreateRequest(AgentDefinitionJson), default);
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        using var createdBody = ReadJson(created);
        var reviewerId = createdBody.RootElement.GetProperty("id").GetString()!;
        Assert.That(reviewerId, Does.Match("\\A[a-z0-9]{8}\\z"));
        Assert.That(reviewerId, Is.Not.EqualTo("reviewer"));
        Assert.That(repository.Items[reviewerId].Instructions, Is.EqualTo("Inspect the diff.\nCheck the tests."));

        var response = await functions.List(CreateRequest(), default);
        using var document = ReadJson(response);
        var agents = document.RootElement.EnumerateArray().ToDictionary(agent => agent.GetProperty("id").GetString()!);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(agents.Keys, Is.EquivalentTo(new[] { "implementer", reviewerId }));
            Assert.That(agents[reviewerId].GetProperty("name").GetString(), Is.EqualTo("Review agent"));
            Assert.That(agents[reviewerId].GetProperty("description").GetString(), Is.EqualTo("Review the changes"));
            Assert.That(agents[reviewerId].GetProperty("instructions").GetString(), Is.EqualTo("Inspect the diff.\nCheck the tests."));
            Assert.That(agents[reviewerId].GetProperty("workspaceAccessMode").GetString(), Is.EqualTo("read-only"));
            Assert.That(agents[reviewerId].GetProperty("allowedHandoffTargets")[0].GetString(), Is.EqualTo("implementer"));
        });

        var payload = JsonNode.Parse(AgentDefinitionJson)!.AsObject();
        payload["id"] = "qa";
        payload["allowedHandoffTargets"] = new JsonArray(reviewerId);
        var handoffToCustomAgent = await functions.Create(CreateRequest(payload.ToJsonString()), default);
        Assert.That(handoffToCustomAgent.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        using var handoffBody = ReadJson(handoffToCustomAgent);
        Assert.That(handoffBody.RootElement.GetProperty("id").GetString(), Does.Match("\\A[a-z0-9]{8}\\z"));
    }

    [Test]
    public async Task Create_BlobDefinitionWriteFails_PropagatesStorageError()
    {
        var repository = new FailingAgentDefinitionRepository();

        Assert.ThrowsAsync<IOException>(async () =>
            await CreateFunctions(repository).Create(CreateRequest(AgentDefinitionJson), default));
    }

    [Test]
    public async Task Sync_ExistingDefinition_UpsertsLatestSource()
    {
        var repository = new MemoryAgentDefinitionRepository();
        repository.Items["implementer"] = Definition("implementer");
        repository.Items["planner"] = Definition("planner");
        var planner = new AgentDefinition
        {
            Id = "planner",
            Name = "Planner",
            Description = "Updated planner",
            Instructions = "Plan the work",
            WorkspaceAccessMode = AgentDefinition.ReadOnly,
            AllowedHandoffTargets = ["implementer"]
        };
        var registry = new AgentRegistry(repository);

        var error = await registry.SyncAsync("planner", planner, default);

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.Null);
            Assert.That(repository.Items["planner"].Description, Is.EqualTo("Updated planner"));
            Assert.That(repository.Items["planner"].AllowedHandoffTargets, Is.EqualTo(new[] { "implementer" }));
        });
    }

    [Test]
    public void Markdown_RoundTripsMultilineMetadataAndNullName()
    {
        var definition = new AgentDefinition
        {
            Id = "reviewer",
            Name = null!,
            Description = "Review changes.\nCheck the tests.",
            Instructions = "Review the diff.",
            WorkspaceAccessMode = AgentDefinition.ReadOnly
        };

        var parsed = AgentDefinitionMarkdown.Parse(AgentDefinitionMarkdown.Format(definition));

        Assert.Multiple(() =>
        {
            Assert.That(parsed.Name, Is.EqualTo("reviewer"));
            Assert.That(parsed.Description, Is.EqualTo(definition.Description));
        });
    }

    [Test]
    public async Task Create_EmptyResource_IsAllowed()
    {
        var definition = new AgentDefinition
        {
            Id = "reviewer",
            Description = "Review changes.",
            Instructions = "Review the diff.",
            WorkspaceAccessMode = AgentDefinition.ReadOnly,
            Resources =
            [
                new AgentDefinitionResource
                {
                    Path = "resources/__init__.py",
                    ContentBase64 = ""
                }
            ]
        };
        var repository = new MemoryAgentDefinitionRepository();

        var result = await new AgentRegistry(repository).CreateAsync(definition, default);

        Assert.That(result.Status, Is.EqualTo(Shared.Enums.AgentCreationStatus.Created));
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
        var repository = new MemoryAgentDefinitionRepository();
        var payload = JsonNode.Parse(AgentDefinitionJson)!.AsObject();
        payload[property] = JsonNode.Parse(value);
        var response = await CreateFunctions(repository).Create(CreateRequest(payload.ToJsonString()), default);
        using var body = ReadJson(response);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(body.RootElement.GetProperty("error").GetString(), Does.Contain(error));
        });
        Assert.That(repository.Items, Is.Empty);
    }

    [TestCase("{")]
    [TestCase("null")]
    [TestCase("{}")]
    public async Task Create_InvalidBodies_ReturnsBadRequest(string body)
    {
        var repository = new MemoryAgentDefinitionRepository();
        var response = await CreateFunctions(repository).Create(CreateRequest(body), default);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(repository.Items, Is.Empty);
    }

    [Test]
    public async Task Create_RepeatedRequestedIds_GeneratesDistinctIds()
    {
        var repository = new MemoryAgentDefinitionRepository();
        repository.Items["implementer"] = Definition("implementer");

        var functions = CreateFunctions(repository);
        var created = await functions.Create(CreateRequest(AgentDefinitionJson), default);
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var second = await functions.Create(CreateRequest(AgentDefinitionJson), default);
        Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        using var firstBody = ReadJson(created);
        using var secondBody = ReadJson(second);
        Assert.That(secondBody.RootElement.GetProperty("id").GetString(), Does.Match("\\A[a-z0-9]{8}\\z"));
        Assert.That(secondBody.RootElement.GetProperty("id").GetString(), Is.Not.EqualTo(firstBody.RootElement.GetProperty("id").GetString()));
        Assert.That(repository.Items, Has.Count.EqualTo(3));
    }

    [Test]
    public async Task Create_ConcurrentRequests_GenerateDistinctIds()
    {
        var repository = new MemoryAgentDefinitionRepository(synchronizeCreates: true);
        var first = new AgentRegistry(repository);
        var second = new AgentRegistry(repository);
        var firstDefinition = Definition("reviewer");
        var secondDefinition = Definition("reviewer");
        var results = await Task.WhenAll(first.CreateAsync(firstDefinition, default), second.CreateAsync(secondDefinition, default));

        Assert.That(results.Select(result => result.Status), Is.All.EqualTo(Shared.Enums.AgentCreationStatus.Created));
        Assert.That(EntityIds.IsValid(firstDefinition.Id), Is.True);
        Assert.That(EntityIds.IsValid(secondDefinition.Id), Is.True);
        Assert.That(firstDefinition.Id, Is.Not.EqualTo(secondDefinition.Id));
        Assert.That(repository.Items, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task Sync_NewCustomDefinition_RequiresEightCharacterId()
    {
        var registry = new AgentRegistry(new MemoryAgentDefinitionRepository());
        var error = await registry.SyncAsync("review-agent", Definition("review-agent"), default);

        Assert.That(error, Does.Contain("eight lowercase alphanumeric characters"));
    }

    [TestCase(nameof(AgentRegistryFunctions.List), "ListAgents", "get", "agents")]
    [TestCase(nameof(AgentRegistryFunctions.Create), "CreateAgent", "post", "agents")]
    [TestCase(nameof(AgentRegistryFunctions.Sync), "SyncAgent", "put", "agents/{id}")]
    public void Registry_FunctionTriggers_RequireFunctionAuthorization(string methodName, string functionName, string httpMethod, string route)
    {
        var method = typeof(AgentRegistryFunctions).GetMethod(methodName)!;
        var function = method.GetCustomAttribute<FunctionAttribute>()!;
        var trigger = method.GetParameters()[0].GetCustomAttribute<HttpTriggerAttribute>()!;
        Assert.Multiple(() =>
        {
            Assert.That(function.Name, Is.EqualTo(functionName));
            Assert.That(trigger.AuthLevel, Is.EqualTo(AuthorizationLevel.Function));
            Assert.That(trigger.Route, Is.EqualTo(route));
            Assert.That(trigger.Methods, Is.EqualTo(new[] { httpMethod }));
        });
    }

    [Test]
    public void CosmosModel_AgentDefinition_IsNotMapped()
    {
        using var context = new DatabaseContext(new DbContextOptionsBuilder<DatabaseContext>()
            .UseCosmos("https://localhost:8081", Convert.ToBase64String(new byte[64]), "test").Options);

        Assert.That(context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AgentDefinition)), Is.Null);
    }

    private static AgentRegistryFunctions CreateFunctions(IAgentDefinitionRepository repository) =>
        new(new AgentRegistry(repository));

    private static AgentDefinition Definition(string id) => new()
    {
        Id = id,
        Description = "Review changes",
        Instructions = "Inspect changes",
        WorkspaceAccessMode = AgentDefinition.ReadOnly
    };

    private static HttpRequestData CreateRequest(string body = "")
    {
        var context = Mock.Of<FunctionContext>();
        var response = new Mock<HttpResponseData>(context);
        response.SetupAllProperties();
        response.Object.Body = new MemoryStream();
        response.Object.Headers = new HttpHeadersCollection();

        var request = new Mock<HttpRequestData>(context);
        request.SetupGet(value => value.Body).Returns(new MemoryStream(Encoding.UTF8.GetBytes(body)));
        request.Setup(value => value.CreateResponse()).Returns(response.Object);

        return request.Object;
    }

    private static JsonDocument ReadJson(HttpResponseData response)
    {
        response.Body.Position = 0;

        return JsonDocument.Parse(response.Body);
    }

    private sealed class MemoryAgentDefinitionRepository(bool synchronizeCreates = false) : IAgentDefinitionRepository
    {
        private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int pendingCreates;

        public ConcurrentDictionary<string, AgentDefinition> Items { get; } = new(StringComparer.Ordinal);

        public Task<List<AgentDefinition>> ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Items.Values.ToList());

        public Task<bool> ExistsAsync(string id, CancellationToken cancellationToken) =>
            Task.FromResult(Items.ContainsKey(id));

        public Task UpsertAsync(AgentDefinition definition, CancellationToken cancellationToken)
        {
            Items[definition.Id] = definition;

            return Task.CompletedTask;
        }

        public async Task<bool> TryCreateAsync(AgentDefinition definition, CancellationToken cancellationToken)
        {
            if (synchronizeCreates)
            {
                if (Interlocked.Increment(ref pendingCreates) == 2)
                {
                    ready.TrySetResult();
                }

                await ready.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            }

            return Items.TryAdd(definition.Id, definition);
        }
    }

    private sealed class FailingAgentDefinitionRepository : IAgentDefinitionRepository
    {
        public Task<List<AgentDefinition>> ListAsync(CancellationToken cancellationToken) => Task.FromResult(new List<AgentDefinition>());
        public Task<bool> ExistsAsync(string id, CancellationToken cancellationToken) => Task.FromResult(id == "implementer");
        public Task<bool> TryCreateAsync(AgentDefinition definition, CancellationToken cancellationToken) =>
            Task.FromException<bool>(new IOException("Blob Storage is unavailable."));

        public Task UpsertAsync(AgentDefinition definition, CancellationToken cancellationToken) =>
            Task.FromException(new IOException("Blob Storage is unavailable."));
    }
}
