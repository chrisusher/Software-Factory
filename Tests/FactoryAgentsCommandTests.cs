using System.Net;
using System.Text;
using System.Text.Json;
using CLI;
using NUnit.Framework;

namespace Tests;

[TestFixture]
[NonParallelizable]
public sealed class FactoryAgentsCommandTests
{
    private static readonly string[] KeyNames =
    [
        "AIFACTORY_CREATE_FACTORY_AGENT_KEY", "AIFACTORY_LIST_FACTORY_AGENT_KEY", "AIFACTORY_READ_FACTORY_AGENT_KEY",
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
    [TestCase("factory-agents", "create", "factory-1", "--name", "Cosmos Agent", "--kind", "cosmos", HttpMethodType.Post, "api/factories/factory-1/agents", "CREATE")]
    [TestCase("factory-agents", "list", "project-1", "factory-1", HttpMethodType.Get, "api/projects/project-1/factories/factory-1/agents", "LIST")]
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
            Assert.That(output.ToString(), Does.Contain("cosmos\tCosmos Agent"));
            Assert.That(output.ToString(), Does.Contain("blob-storage\tBlob Storage Agent"));
        }

        if (operation == "CREATE" && args.Contains("--kind", StringComparer.Ordinal))
        {
            using var requestBody = JsonDocument.Parse(handler.Body!);
            Assert.That(requestBody.RootElement.GetProperty("kind").GetString(), Is.EqualTo("cosmos"));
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

        public string? Body
        {
            get; private set;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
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
                HttpMethodType.Get when request.RequestUri!.AbsolutePath.EndsWith("/agents", StringComparison.Ordinal) => "[{\"id\":\"agent-cosmos\",\"factoryId\":\"factory-1\",\"name\":\"Cosmos Agent\",\"kind\":\"cosmos\"},{\"id\":\"agent-blob\",\"factoryId\":\"factory-1\",\"name\":\"Blob Storage Agent\",\"kind\":\"blob-storage\"}]",
                HttpMethodType.Get => "{\"id\":\"agent-1\",\"factoryId\":\"factory-1\",\"name\":\"Builder\",\"kind\":\"custom\"}",
                HttpMethodType.Post => "{\"id\":\"agent-created\",\"kind\":\"custom\"}",
                _ => "{}"
            };
            await Task.CompletedTask;

            return new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
        }
    }
}
