using System.Net;
using System.Text;
using CLI;
using NUnit.Framework;

namespace Tests;

[TestFixture]
[NonParallelizable]
public sealed class FactoriesCommandTests
{
    private static readonly string[] KeyNames =
    [
        "AIFACTORY_CREATE_FACTORY_KEY", "AIFACTORY_LIST_FACTORY_KEY", "AIFACTORY_READ_FACTORY_KEY",
        "AIFACTORY_UPDATE_FACTORY_KEY", "AIFACTORY_DELETE_FACTORY_KEY", "AIFACTORY_API_URL"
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
            Environment.SetEnvironmentVariable(pair.Key, pair.Value);
    }

    [TestCase("factories", "create", "--organisation-id", "team", "--project-id", "project-1", "--name", "Factory", HttpMethodType.Post, "api/projects/project-1/factories", "CREATE")]
    [TestCase("factories", "list", "project-1", HttpMethodType.Get, "api/projects/project-1/factories", "LIST")]
    [TestCase("factories", "get", "project-1", "factory-1", HttpMethodType.Get, "api/projects/project-1/factories/factory-1", "READ")]
    [TestCase("factories", "update", "factory-1", "--project-id", "project-1", "--name", "Factory Next", HttpMethodType.Put, "api/projects/project-1/factories/factory-1", "UPDATE")]
    [TestCase("factories", "delete", "project-1", "factory-1", HttpMethodType.Delete, "api/projects/project-1/factories/factory-1", "DELETE")]
    public async Task Command_FactoryOperation_SendsHttpRequest(params object[] values)
    {
        var method = (HttpMethodType)values[^3];
        var path = (string)values[^2];
        var operation = (string)values[^1];
        var args = values[..^3].Cast<string>().ToArray();
        var handler = new FactoryHandler(method, path, $"secret-AIFACTORY_{operation}_FACTORY_KEY");
        var exitCode = await LoginCommand.InvokeAsync(args, handler);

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
            Assert.That(handler.Key, Is.EqualTo($"secret-AIFACTORY_{operation}_FACTORY_KEY"));
        });

        if (method is HttpMethodType.Post or HttpMethodType.Put)
        {
            Assert.That(handler.Body, Does.Contain("projectId"));

            if (method == HttpMethodType.Post)
            {
                Assert.That(handler.Body, Does.Contain("organisationId"));
            }
            Assert.That(handler.Body, method == HttpMethodType.Post ? Does.Not.Contain("id") : Does.Contain("id"));
        }
    }

    private sealed class FactoryHandler(HttpMethodType expectedMethod, string expectedPath, string expectedKey) : HttpMessageHandler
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
            Method = request.Method;
            Uri = request.RequestUri!.ToString();
            Key = request.Headers.GetValues("x-functions-key").Single();
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Assert.That(Uri, Does.EndWith(expectedPath));
            Assert.That(Key, Is.EqualTo(expectedKey));

            return new HttpResponseMessage(expectedMethod == HttpMethodType.Delete ? HttpStatusCode.NoContent :
                expectedMethod == HttpMethodType.Post ? HttpStatusCode.Created : HttpStatusCode.OK)
            {
                Content = new StringContent(expectedMethod == HttpMethodType.Get ? "[]" :
                    expectedMethod == HttpMethodType.Post ? "{\"id\":\"generated-factory-id\"}" : "{}", Encoding.UTF8, "application/json")
            };
        }
    }
}
