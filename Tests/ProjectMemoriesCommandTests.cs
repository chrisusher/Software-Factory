using System.Net;
using System.Text;
using System.Text.Json;
using CLI;
using NUnit.Framework;

namespace Tests;

[TestFixture]
[NonParallelizable]
public sealed class ProjectMemoriesCommandTests
{
    private static readonly string[] KeyNames =
    [
        "AIFACTORY_API_URL",
        "AIFACTORY_CREATE_MEMORY_KEY",
        "AIFACTORY_LIST_MEMORY_KEY",
        "AIFACTORY_READ_MEMORY_KEY"
    ];

    private readonly Dictionary<string, string?> previous = [];
    private TextWriter? output;
    private TextWriter? error;
    private StringWriter stdout = null!;
    private StringWriter stderr = null!;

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
        stderr = new StringWriter();
        Console.SetOut(stdout);
        Console.SetError(stderr);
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
        stderr.Dispose();
    }

    [Test]
    public async Task Create_ReadsMarkdownAndSendsProjectScopedRequest()
    {
        var file = Path.GetTempFileName();

        try
        {
            const string markdown = "# Important\n\nKeep this exact.\n";
            await File.WriteAllTextAsync(file, markdown);
            var handler = new MemoryHandler(
                HttpMethod.Post,
                "https://example.test/root/api/projects/project-1/memories",
                "secret-AIFACTORY_CREATE_MEMORY_KEY",
                HttpStatusCode.Created,
                """{"id":"memory01","projectId":"project-1","categories":["architecture","operations"],"description":"Keep this","createdAt":"2027-01-02T12:00:00Z","markdown":"# Important\\n\\nKeep this exact.\\n"}""");

            var exit = await LoginCommand.InvokeAsync(
                ["memories", "create", "project-1", "--description", "Keep this", "--category", "architecture", "--category", "operations", "--markdown-file", file], handler);

            using var body = JsonDocument.Parse(handler.Body!);
            Assert.Multiple(() =>
            {
                Assert.That(exit, Is.Zero);
                Assert.That(handler.Method, Is.EqualTo(HttpMethod.Post));
                Assert.That(handler.Key, Is.EqualTo("secret-AIFACTORY_CREATE_MEMORY_KEY"));
                Assert.That(body.RootElement.TryGetProperty("projectId", out _), Is.False);
                Assert.That(body.RootElement.GetProperty("categories").EnumerateArray().Select(value => value.GetString()), Is.EqualTo(new[] { "architecture", "operations" }));
                Assert.That(body.RootElement.GetProperty("description").GetString(), Is.EqualTo("Keep this"));
                Assert.That(body.RootElement.GetProperty("markdown").GetString(), Is.EqualTo(markdown));
                Assert.That(stdout.ToString(), Does.Contain("Created memory 'memory01'."));
            });
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Test]
    public async Task ListUsesListKeyAndDisplaysMemoryMetadata()
    {
        var handler = new MemoryHandler(
            HttpMethod.Get,
            "https://example.test/root/api/projects/project-1/memories",
            "secret-AIFACTORY_LIST_MEMORY_KEY",
            HttpStatusCode.OK,
            """[{"id":"memory01","projectId":"project-1","categories":["notes"],"description":"Project notes","createdAt":"2027-01-02T12:00:00Z","markdown":"# Notes"}]""");

        var exit = await LoginCommand.InvokeAsync(["memories", "list", "project-1"], handler);

        Assert.Multiple(() =>
        {
            Assert.That(exit, Is.Zero);
            Assert.That(handler.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(handler.Key, Is.EqualTo("secret-AIFACTORY_LIST_MEMORY_KEY"));
            Assert.That(stdout.ToString(), Does.Contain("memory01\t2027-01-02T12:00:00.0000000Z\tnotes\tProject notes"));
        });
    }

    [Test]
    public async Task GetPrintsMemoryMetadataAndFullMarkdown()
    {
        const string markdown = "# Notes\n\nKeep every line.\n";
        var response = JsonSerializer.Serialize(new
        {
            id = "memory01",
            projectId = "project-1",
            categories = new[] { "notes", "architecture" },
            description = "Project notes",
            createdAt = DateTime.Parse("2027-01-02T12:00:00Z").ToUniversalTime(),
            markdown
        });
        var handler = new MemoryHandler(
            HttpMethod.Get,
            "https://example.test/root/api/projects/project-1/memories/memory01",
            "secret-AIFACTORY_READ_MEMORY_KEY",
            HttpStatusCode.OK,
            response);

        var exit = await LoginCommand.InvokeAsync(["memories", "get", "project-1", "memory01"], handler);

        Assert.Multiple(() =>
        {
            Assert.That(exit, Is.Zero);
            Assert.That(handler.Key, Is.EqualTo("secret-AIFACTORY_READ_MEMORY_KEY"));
            Assert.That(stdout.ToString(), Does.Contain("Categories: notes, architecture"));
            Assert.That(stdout.ToString(), Does.EndWith(markdown));
        });
    }

    [Test]
    public async Task CreateWithUnreadableMarkdownFileDoesNotSendRequest()
    {
        var handler = new MemoryHandler(HttpMethod.Post, string.Empty, string.Empty, HttpStatusCode.Created, "{}");
        var exit = await LoginCommand.InvokeAsync(
            ["memories", "create", "project-1", "--description", "Notes", "--category", "notes", "--markdown-file", Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString())], handler);

        Assert.Multiple(() =>
        {
            Assert.That(exit, Is.Not.Zero);
            Assert.That(stderr.ToString(), Does.Contain("Cannot read Markdown file"));
            Assert.That(handler.Method, Is.Null);
        });
    }

    private sealed class MemoryHandler(
        HttpMethod expectedMethod,
        string expectedUri,
        string expectedKey,
        HttpStatusCode status,
        string response) : HttpMessageHandler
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
            Assert.Multiple(() =>
            {
                Assert.That(Method, Is.EqualTo(expectedMethod));
                Assert.That(Uri, Is.EqualTo(expectedUri));
                Assert.That(Key, Is.EqualTo(expectedKey));
            });

            return new HttpResponseMessage(status)
            {
                Content = new StringContent(response, Encoding.UTF8, "application/json")
            };
        }
    }
}
