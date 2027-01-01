using System.Net;
using System.Text;
using CLI;
using NUnit.Framework;

namespace Tests;

[TestFixture]
[NonParallelizable]
public sealed class FactoryAgentsCommandTests
{
    private static readonly string[] KeyNames =
    [
        "AIFACTORY_SYNC_AGENT_KEY", "AIFACTORY_CREATE_FACTORY_AGENT_KEY", "AIFACTORY_LIST_FACTORY_AGENT_KEY", "AIFACTORY_READ_FACTORY_AGENT_KEY",
        "AIFACTORY_UPDATE_FACTORY_AGENT_KEY", "AIFACTORY_DELETE_FACTORY_AGENT_KEY", "AIFACTORY_API_URL"
    ];

    private readonly Dictionary<string, string?> previous = [];

    [SetUp]
    public void SetUp()
    {
        foreach (var name in KeyNames)
        {
            previous[name] = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, name == "AIFACTORY_API_URL" ? "https://example.test/root/" : $"secret-{name}");
        }
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var pair in previous)
        {
            Environment.SetEnvironmentVariable(pair.Key, pair.Value);
        }
    }

    [TestCase("factory-agents", "create", "factory-1", "--name", "Builder", HttpMethodType.Post, "api/factories/factory-1/agents", "CREATE")]
    [TestCase("factory-agents", "list", "factory-1", HttpMethodType.Get, "api/factories/factory-1/agents", "LIST")]
    [TestCase("factory-agents", "get", "factory-1", "agent-1", HttpMethodType.Get, "api/factories/factory-1/agents/agent-1", "READ")]
    [TestCase("factory-agents", "update", "agent-1", "--factory-id", "factory-1", "--name", "Builder Next", HttpMethodType.Put, "api/factories/factory-1/agents/agent-1", "UPDATE")]
    [TestCase("factory-agents", "delete", "factory-1", "agent-1", HttpMethodType.Delete, "api/factories/factory-1/agents/agent-1", "DELETE")]
    public async Task Command_FactoryAgentOperation_SendsHttpRequest(params object[] values)
    {
        var method = (HttpMethodType)values[^3];
        var path = (string)values[^2];
        var operation = (string)values[^1];
        var args = values[..^3].Cast<string>().ToArray();
        var handler = new FactoryAgentHandler(method, path, $"secret-AIFACTORY_{operation}_FACTORY_AGENT_KEY");
        using var output = new StringWriter();
        var originalOutput = Console.Out;
        Console.SetOut(output);
        int exitCode;

        try
        {
            exitCode = await LoginCommand.InvokeAsync(args, handler);
        }
        finally
        {
            Console.SetOut(originalOutput);
        }

        Assert.Multiple(() =>
        {
            Assert.That(exitCode, Is.Zero);
            Assert.That(handler.Method, Is.EqualTo(method switch
            {
                HttpMethodType.Post => HttpMethod.Post,
                HttpMethodType.Get => HttpMethod.Get,
                HttpMethodType.Put => HttpMethod.Put,
                _ => HttpMethod.Delete
            }));
            Assert.That(handler.Uri, Is.EqualTo($"https://example.test/root/{path}"));
            Assert.That(handler.Key, Is.EqualTo($"secret-AIFACTORY_{operation}_FACTORY_AGENT_KEY"));
        });

        if (operation == "LIST")
        {
            Assert.That(output.ToString(), Does.Contain("agent-cosmos\tfactory-1\tCosmos Agent"));
            Assert.That(output.ToString(), Does.Contain("agent-blob\tfactory-1\tBlob Storage Agent"));
        }
    }

    [Test]
    public async Task Sync_UploadsMarkdownAndCreatesOnlyMissingFactoryAgents()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            var implementerDirectory = Path.Combine(directory, "implementer");
            var plannerDirectory = Path.Combine(directory, "planner");
            Directory.CreateDirectory(Path.Combine(implementerDirectory, "resources"));
            Directory.CreateDirectory(plannerDirectory);
            await File.WriteAllTextAsync(Path.Combine(implementerDirectory, "AGENT.md"), "---\nid: implementer\nname: Blob Storage Agent\ndescription: Implement changes.\nworkspaceAccessMode: workspace-write\nallowedHandoffTargets: []\n---\n\nImplement changes.\n");
            await File.WriteAllTextAsync(Path.Combine(implementerDirectory, "resources", "guide.md"), "Build and verify the change.\n");
            await File.WriteAllTextAsync(Path.Combine(plannerDirectory, "AGENT.md"), "---\nid: planner\nname: Cosmos Agent\ndescription: Plan changes.\nworkspaceAccessMode: read-only\nallowedHandoffTargets: [\"implementer\"]\n---\n\nPlan changes.\n");
            var handler = new SyncHandler();

            var exit = await LoginCommand.InvokeAsync(["factory-agents", "sync", "factory-1", "--data-dir", directory], handler);

            Assert.Multiple(() =>
            {
                Assert.That(exit, Is.Zero);
                Assert.That(handler.Requests, Has.Count.EqualTo(4));
                Assert.That(handler.Requests[0].Method, Is.EqualTo(HttpMethod.Put));
                Assert.That(handler.Requests[0].Path, Is.EqualTo("/root/api/agents/implementer"));
                Assert.That(handler.Requests[0].Key, Is.EqualTo("secret-AIFACTORY_SYNC_AGENT_KEY"));
                Assert.That(handler.Requests[0].Body, Does.Contain("\"id\":\"implementer\""));
                Assert.That(handler.Requests[0].Body, Does.Contain("\"path\":\"resources/guide.md\""));
                Assert.That(handler.Requests[1].Path, Is.EqualTo("/root/api/agents/planner"));
                Assert.That(handler.Requests[1].Body, Does.Contain("\"id\":\"planner\""));
                Assert.That(handler.Requests[2].Method, Is.EqualTo(HttpMethod.Get));
                Assert.That(handler.Requests[3].Body, Does.Contain("\"definitionId\":\"implementer\""));
                Assert.That(handler.Requests[3].Key, Is.EqualTo("secret-AIFACTORY_CREATE_FACTORY_AGENT_KEY"));
                Assert.That(handler.Requests.Any(request => request.Body?.Contains("\"id\":\"planner\"", StringComparison.Ordinal) == true && request.Path == "/root/api/factories/factory-1/agents"), Is.False);
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class FactoryAgentHandler(HttpMethodType expectedMethod, string expectedPath, string expectedKey) : HttpMessageHandler
    {
        public HttpMethod? Method
        {
            get; private set;
        }

        public string? Uri
        {
            get; private set;
        }
        public string? Key
        {
            get; private set;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Method = request.Method;
            Uri = request.RequestUri!.ToString();
            Key = request.Headers.GetValues("x-functions-key").Single();
            Assert.That(Uri, Does.EndWith(expectedPath));
            Assert.That(Key, Is.EqualTo(expectedKey));
            Assert.That(Method, Is.EqualTo(expectedMethod switch
            {
                HttpMethodType.Post => HttpMethod.Post,
                HttpMethodType.Get => HttpMethod.Get,
                HttpMethodType.Put => HttpMethod.Put,
                _ => HttpMethod.Delete
            }));
            var status = expectedMethod switch
            {
                HttpMethodType.Delete => HttpStatusCode.NoContent,
                HttpMethodType.Post => HttpStatusCode.Created,
                _ => HttpStatusCode.OK
            };
            var body = expectedMethod switch
            {
                HttpMethodType.Get when request.RequestUri!.AbsolutePath.EndsWith("/agents", StringComparison.Ordinal) => "[{\"id\":\"agent-cosmos\",\"factoryId\":\"factory-1\",\"name\":\"Cosmos Agent\"},{\"id\":\"agent-blob\",\"factoryId\":\"factory-1\",\"name\":\"Blob Storage Agent\"}]",
                HttpMethodType.Get => "{\"id\":\"agent-1\",\"factoryId\":\"factory-1\",\"name\":\"Builder\"}",
                HttpMethodType.Post => "{\"id\":\"agent-created\"}",
                _ => "{}"
            };
            await Task.CompletedTask;

            return new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class SyncHandler : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Path, string Key, string? Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var key = request.Headers.GetValues("x-functions-key").Single();
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.Method, path, key, body));
            var status = request.Method == HttpMethod.Post && path == "/root/api/agents" && Requests.Count == 2
                ? HttpStatusCode.Conflict
                    : request.Method == HttpMethod.Post
                        ? HttpStatusCode.Created
                        : HttpStatusCode.OK;
            var responseBody = request.Method == HttpMethod.Get
                ? "[{\"id\":\"abcdefgh\",\"factoryId\":\"factory-1\",\"definitionId\":\"planner\",\"name\":\"Cosmos Agent\"}]"
                : "{}";

            return new HttpResponseMessage(status)
            {
                Content = new StringContent(responseBody, Encoding.UTF8, "application/json")
            };
        }
    }
}
