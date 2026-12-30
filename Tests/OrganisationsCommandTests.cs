using System.Net;
using System.Text;
using CLI;
using NUnit.Framework;

namespace Tests;

[TestFixture]
[NonParallelizable]
public sealed class OrganisationsCommandTests
{
    private static readonly string[] KeyNames =
    [
        "AIFACTORY_CREATE_ORGANISATION_KEY", "AIFACTORY_LIST_ORGANISATION_KEY", "AIFACTORY_READ_ORGANISATION_KEY",
        "AIFACTORY_UPDATE_ORGANISATION_KEY", "AIFACTORY_DELETE_ORGANISATION_KEY", "AIFACTORY_API_URL"
    ];

    private readonly Dictionary<string, string?> previous = [];
    private TextWriter? output;
    private TextWriter? error;
    private StringWriter stdout = null!;

    [SetUp]
    public void SetUp()
    {
        foreach (var name in KeyNames)
        {
            previous[name] = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, name == "AIFACTORY_API_URL" ? "https://example.test/root/" : $"secret-{name}");
        }

        output = Console.Out;
        error = Console.Error;
        stdout = new StringWriter();
        Console.SetOut(stdout);
        Console.SetError(new StringWriter());
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var pair in previous)
        {
            Environment.SetEnvironmentVariable(pair.Key, pair.Value);
        }

        Console.SetOut(output!);
        Console.SetError(error!);
        stdout.Dispose();
    }

    [TestCase("organisations", "create", "team", "--azure-devops-url", "https://dev.azure.com/team", HttpMethodType.Post, "api/organisations", "CREATE")]
    [TestCase("organisations", "list", HttpMethodType.Get, "api/organisations", "LIST")]
    [TestCase("organisations", "get", "team", HttpMethodType.Get, "api/organisations/team", "READ")]
    [TestCase("organisations", "update", "team", "--azure-devops-url", "https://dev.azure.com/new", HttpMethodType.Put, "api/organisations/team", "UPDATE")]
    [TestCase("organisations", "delete", "team", HttpMethodType.Delete, "api/organisations/team", "DELETE")]
    public async Task Command_OrganisationOperation_SendsHttpRequest(params object[] values)
    {
        var method = (HttpMethodType)values[^3];
        var path = (string)values[^2];
        var operation = (string)values[^1];
        var args = values[..^3].Cast<string>().ToArray();
        var handler = new OrganisationHandler(method, path, $"secret-AIFACTORY_{operation}_ORGANISATION_KEY");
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
            Assert.That(handler.Key, Is.EqualTo($"secret-AIFACTORY_{operation}_ORGANISATION_KEY"));
        });

        if (method is HttpMethodType.Post or HttpMethodType.Put)
        {
            Assert.That(handler.Body, Does.Contain("azureDevOpsOrganisationUrl"));
        }
    }

    private enum HttpMethodType
    {
        Get,
        Post,
        Put,
        Delete
    }

    private sealed class OrganisationHandler(HttpMethodType expectedMethod, string expectedPath, string expectedKey) : HttpMessageHandler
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
                Content = new StringContent(expectedMethod == HttpMethodType.Get ? "[]" : "{}", Encoding.UTF8, "application/json")
            };
        }
    }
}
