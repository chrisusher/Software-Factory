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
        "AIFACTORY_LIST_AGENTS_KEY", "AIFACTORY_SYNC_AGENT_KEY", "AIFACTORY_CREATE_FACTORY_AGENT_KEY", "AIFACTORY_LIST_FACTORY_AGENT_KEY", "AIFACTORY_READ_FACTORY_AGENT_KEY",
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

    [TestCase("factory-agents", "create", "factory1", "--name", "Builder", HttpMethodType.Post, "api/factories/factory1/agents", "CREATE")]
    [TestCase("factory-agents", "list", "factory1", HttpMethodType.Get, "api/factories/factory1/agents", "LIST")]
    [TestCase("factory-agents", "get", "factory1", "agent001", HttpMethodType.Get, "api/factories/factory1/agents/agent001", "READ")]
    [TestCase("factory-agents", "update", "agent001", "--factory-id", "factory1", "--name", "Builder Next", HttpMethodType.Put, "api/factories/factory1/agents/agent001", "UPDATE")]
    [TestCase("factory-agents", "delete", "factory1", "agent001", HttpMethodType.Delete, "api/factories/factory1/agents/agent001", "DELETE")]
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
            Assert.That(output.ToString(), Does.Contain("cosmos01\tfactory1\tCosmos Agent"));
            Assert.That(output.ToString(), Does.Contain("blob0001\tfactory1\tBlob Storage Agent"));
        }
    }

    [Test]
    public async Task Sync_UploadsMarkdownAndCreatesOnlyMissingFactoryAgents()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            var alphaDirectory = Path.Combine(directory, "alpha");
            var zetaDirectory = Path.Combine(directory, "zeta");
            Directory.CreateDirectory(Path.Combine(zetaDirectory, "resources"));
            Directory.CreateDirectory(alphaDirectory);
            await File.WriteAllTextAsync(Path.Combine(zetaDirectory, "AGENT.md"), "---\nid: zeta\nname: Zeta Agent\ndescription: Implement changes.\nworkspaceAccessMode: workspace-write\nallowedHandoffTargets: []\n---\n\nImplement changes.\n");
            await File.WriteAllTextAsync(Path.Combine(zetaDirectory, "resources", "guide.md"), "Build and verify the change.\n");
            await File.WriteAllBytesAsync(Path.Combine(zetaDirectory, "resources", "__init__.py"), []);
            await File.WriteAllTextAsync(Path.Combine(alphaDirectory, "AGENT.md"), "---\nid: alpha\nname: Alpha Agent\ndescription: Plan changes.\nworkspaceAccessMode: read-only\nallowedHandoffTargets: [\"zeta\"]\n---\n\nPlan changes.\n");
            var handler = new SyncHandler();

            var exit = await LoginCommand.InvokeAsync(["factory-agents", "sync", "factory1", "--data-dir", directory], handler);

            Assert.Multiple(() =>
            {
                Assert.That(exit, Is.Zero);
                Assert.That(handler.Requests, Has.Count.EqualTo(5));
                Assert.That(handler.Requests[0].Method, Is.EqualTo(HttpMethod.Get));
                Assert.That(handler.Requests[0].Path, Is.EqualTo("/root/api/agents"));
                Assert.That(handler.Requests[0].Key, Is.EqualTo("secret-AIFACTORY_LIST_AGENTS_KEY"));
                Assert.That(handler.Requests[1].Method, Is.EqualTo(HttpMethod.Put));
                Assert.That(handler.Requests[1].Path, Is.EqualTo("/root/api/agents/zeta"));
                Assert.That(handler.Requests[1].Key, Is.EqualTo("secret-AIFACTORY_SYNC_AGENT_KEY"));
                Assert.That(handler.Requests[1].Body, Does.Contain("\"path\":\"resources/guide.md\""));
                Assert.That(handler.Requests[1].Body, Does.Contain("\"contentBase64\":\"\""));
                Assert.That(handler.Requests[2].Path, Is.EqualTo("/root/api/agents/alpha"));
                Assert.That(handler.Requests[3].Method, Is.EqualTo(HttpMethod.Get));
                Assert.That(handler.Requests[4].Body, Does.Contain("\"definitionId\":\"zeta\""));
                Assert.That(handler.Requests[4].Key, Is.EqualTo("secret-AIFACTORY_CREATE_FACTORY_AGENT_KEY"));
                Assert.That(handler.Requests.Any(request => request.Body?.Contains("\"definitionId\":\"alpha\"", StringComparison.Ordinal) == true), Is.False);
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task Sync_ReportsHandoffDependencyCycle()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            foreach (var (id, target) in new[] { ("alpha", "zeta"), ("zeta", "alpha") })
            {
                var agentDirectory = Path.Combine(directory, id);
                Directory.CreateDirectory(agentDirectory);
                await File.WriteAllTextAsync(Path.Combine(agentDirectory, "AGENT.md"),
                    $"---\nid: {id}\nname: {id}\ndescription: Plan changes.\nworkspaceAccessMode: read-only\nallowedHandoffTargets: [\"{target}\"]\n---\n\nPlan changes.\n");
            }

            var handler = new SyncHandler();
            using var error = new StringWriter();
            var originalError = Console.Error;
            Console.SetError(error);
            int exit;

            try
            {
                exit = await LoginCommand.InvokeAsync(["factory-agents", "sync", "factory1", "--data-dir", directory], handler);
            }
            finally
            {
                Console.SetError(originalError);
            }

            Assert.Multiple(() =>
            {
                Assert.That(exit, Is.EqualTo(1));
                Assert.That(error.ToString(), Does.Contain("dependency cycle"));
                Assert.That(handler.Requests, Has.Count.EqualTo(1));
                Assert.That(handler.Requests[0].Path, Is.EqualTo("/root/api/agents"));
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
                HttpMethodType.Get when request.RequestUri!.AbsolutePath.EndsWith("/agents", StringComparison.Ordinal) => "[{\"id\":\"cosmos01\",\"factoryId\":\"factory1\",\"name\":\"Cosmos Agent\"},{\"id\":\"blob0001\",\"factoryId\":\"factory1\",\"name\":\"Blob Storage Agent\"}]",
                HttpMethodType.Get => "{\"id\":\"agent001\",\"factoryId\":\"factory1\",\"name\":\"Builder\"}",
                HttpMethodType.Post => "{\"id\":\"created01\"}",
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
            var responseBody = path == "/root/api/agents"
                ? "[]"
                : request.Method == HttpMethod.Get
                    ? "[{\"id\":\"agent001\",\"factoryId\":\"factory1\",\"definitionId\":\"alpha\",\"name\":\"Alpha Agent\"}]"
                    : "{}";

            return new HttpResponseMessage(request.Method == HttpMethod.Post ? HttpStatusCode.Created : HttpStatusCode.OK)
            {
                Content = new StringContent(responseBody, Encoding.UTF8, "application/json")
            };
        }
    }
}
