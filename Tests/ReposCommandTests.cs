using System.Net;
using System.Text;
using CLI;
using NUnit.Framework;

namespace Tests;

[TestFixture]
[NonParallelizable]
public sealed class ReposCommandTests
{
    private static readonly string[] KeyNames =
    [
        "AIFACTORY_CREATE_REPO_KEY", "AIFACTORY_LIST_REPO_KEY", "AIFACTORY_READ_REPO_KEY",
        "AIFACTORY_UPDATE_REPO_KEY", "AIFACTORY_DELETE_REPO_KEY", "AIFACTORY_API_URL"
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

    [TestCase("repos", "create", "project-1", "--provider", "ADO", HttpMethodType.Post, "api/projects/project-1/repos", "CREATE")]
    [TestCase("repos", "list", "project-1", HttpMethodType.Get, "api/projects/project-1/repos", "LIST")]
    [TestCase("repos", "get", "project-1", "repo-1", HttpMethodType.Get, "api/projects/project-1/repos/repo-1", "READ")]
    [TestCase("repos", "update", "project-1", "repo-1", "--provider", "GitHub", HttpMethodType.Put, "api/projects/project-1/repos/repo-1", "UPDATE")]
    [TestCase("repos", "delete", "project-1", "repo-1", HttpMethodType.Delete, "api/projects/project-1/repos/repo-1", "DELETE")]
    public async Task Command_RepoOperation_SendsHttpRequest(params object[] values)
    {
        var method = (HttpMethodType)values[^3];
        var path = (string)values[^2];
        var operation = (string)values[^1];
        var args = values[..^3].Cast<string>().ToArray();
        var handler = new RepoHandler(method, path, $"secret-AIFACTORY_{operation}_REPO_KEY");

        Assert.That(await LoginCommand.InvokeAsync(args, handler), Is.Zero);
        Assert.Multiple(() =>
        {
            Assert.That(handler.Method, Is.EqualTo(method switch
            {
                HttpMethodType.Post => HttpMethod.Post,
                HttpMethodType.Get => HttpMethod.Get,
                HttpMethodType.Put => HttpMethod.Put,
                _ => HttpMethod.Delete
            }));
            Assert.That(handler.Uri, Is.EqualTo($"https://example.test/root/{path}"));
            Assert.That(handler.Key, Is.EqualTo($"secret-AIFACTORY_{operation}_REPO_KEY"));
        });

        if (method is HttpMethodType.Post or HttpMethodType.Put)
        {
            Assert.That(handler.Body, Does.Contain("projectId"));
            Assert.That(handler.Body, Does.Contain("provider"));
        }
    }

    private sealed class RepoHandler(HttpMethodType expectedMethod, string expectedPath, string expectedKey) : HttpMessageHandler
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
            Assert.That(Method, Is.EqualTo(expectedMethod switch
            {
                HttpMethodType.Post => HttpMethod.Post,
                HttpMethodType.Get => HttpMethod.Get,
                HttpMethodType.Put => HttpMethod.Put,
                _ => HttpMethod.Delete
            }));

            var content = expectedMethod switch
            {
                HttpMethodType.Post => "{\"id\":\"repo-1\",\"projectId\":\"project-1\",\"provider\":\"ADO\"}",
                HttpMethodType.Get => "{\"id\":\"repo-1\",\"projectId\":\"project-1\",\"provider\":\"ADO\"}",
                HttpMethodType.Put => "{\"id\":\"repo-1\",\"projectId\":\"project-1\",\"provider\":\"GitHub\"}",
                _ => string.Empty
            };

            return new HttpResponseMessage(expectedMethod == HttpMethodType.Delete ? HttpStatusCode.NoContent : HttpStatusCode.OK)
            {
                Content = new StringContent(content, Encoding.UTF8, "application/json")
            };
        }
    }
}
