using System.Net;
using System.Text.Json;
using CLI;
using NUnit.Framework;

namespace Tests;

[NonParallelizable]
public class AgentsCommandTests
{
    private string? api;
    private string? createKey;
    private string? listKey;
    private TextWriter? output;
    private TextWriter? error;
    private StringWriter stdout = null!;
    private StringWriter stderr = null!;

    [SetUp]
    public void SetUp()
    {
        api = Environment.GetEnvironmentVariable("AIFACTORY_API_URL");
        createKey = Environment.GetEnvironmentVariable("AIFACTORY_CREATE_AGENT_KEY");
        listKey = Environment.GetEnvironmentVariable("AIFACTORY_LIST_AGENTS_KEY");
        Environment.SetEnvironmentVariable("AIFACTORY_API_URL", "https://example.test/base/");
        Environment.SetEnvironmentVariable("AIFACTORY_CREATE_AGENT_KEY", "create-secret");
        Environment.SetEnvironmentVariable("AIFACTORY_LIST_AGENTS_KEY", "list-secret");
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
        Environment.SetEnvironmentVariable("AIFACTORY_API_URL", api);
        Environment.SetEnvironmentVariable("AIFACTORY_CREATE_AGENT_KEY", createKey);
        Environment.SetEnvironmentVariable("AIFACTORY_LIST_AGENTS_KEY", listKey);
        Console.SetOut(output!);
        Console.SetError(error!);
        stdout.Dispose();
        stderr.Dispose();
    }

    [Test]
    public async Task CreateSendsInstructionsAndRepeatedTargetsWithCreateKey()
    {
        var file = Path.GetTempFileName();

        try
        {
            await File.WriteAllTextAsync(file, "Review the changes.\n");
            var handler = new RegistryHandler(HttpStatusCode.Created, "{\"id\":\"a1b2c3d4\"}");
            var exit = await LoginCommand.InvokeAsync(["agents", "create", "--name", "Review agent", "--description", "Review changes", "--instructions-file", file, "--access", "read-only", "--handoff-to", "planner", "--handoff-to", "implementer"], handler);
            using var body = JsonDocument.Parse(handler.Body!);
            Assert.Multiple(() =>
            {
                Assert.That(exit, Is.Zero);
                Assert.That(handler.Method, Is.EqualTo(HttpMethod.Post));
                Assert.That(handler.Uri, Is.EqualTo("https://example.test/base/api/agents"));
                Assert.That(handler.Key, Is.EqualTo("create-secret"));
                Assert.That(body.RootElement.GetProperty("name").GetString(), Is.EqualTo("Review agent"));
                Assert.That(body.RootElement.GetProperty("instructions").GetString(), Is.EqualTo("Review the changes.\n"));
                Assert.That(body.RootElement.GetProperty("workspaceAccessMode").GetString(), Is.EqualTo("read-only"));
                Assert.That(body.RootElement.GetProperty("allowedHandoffTargets").EnumerateArray().Select(x => x.GetString()), Is.EqualTo(new[] { "planner", "implementer" }));
                Assert.That(stdout.ToString(), Does.Contain("Created agent 'a1b2c3d4'."));
            });
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Test]
    public async Task ListSendsListKeyAndDisplaysAgents()
    {
        var handler = new RegistryHandler(HttpStatusCode.OK, "[{\"id\":\"planner\",\"description\":\"Plan work\",\"workspaceAccessMode\":\"read-only\"}]");
        var exit = await LoginCommand.InvokeAsync(["agents", "list"], handler);
        Assert.Multiple(() =>
        {
            Assert.That(exit, Is.Zero);
            Assert.That(handler.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(handler.Key, Is.EqualTo("list-secret"));
            Assert.That(stdout.ToString(), Does.Contain("planner\tread-only\tPlan work"));
        });
    }

    [TestCase(HttpStatusCode.BadRequest, "Unknown handoff target 'missing'.")]
    [TestCase(HttpStatusCode.Conflict, "Agent 'planner' already exists.")]
    public async Task RegistryValidationErrorsAreShown(HttpStatusCode status, string message)
    {
        var file = Path.GetTempFileName();

        try
        {
            var handler = new RegistryHandler(status, JsonSerializer.Serialize(new
            {
                error = message
            }));
            var exit = await LoginCommand.InvokeAsync(["agents", "create", "--name", "Planner", "--description", "Plan", "--instructions-file", file, "--access", "read-only"], handler);
            Assert.That(exit, Is.Not.Zero);
            Assert.That(stderr.ToString(), Does.Contain(message));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Test]
    public async Task PermissionFailureIdentifiesRequiredKey()
    {
        var exit = await LoginCommand.InvokeAsync(["agents", "list"], new RegistryHandler(HttpStatusCode.Forbidden, ""));
        Assert.That(exit, Is.Not.Zero);
        Assert.That(stderr.ToString(), Does.Contain("AIFACTORY_LIST_AGENTS_KEY"));
    }

    [Test]
    public async Task UnreadableFileDoesNotSendRequest()
    {
        var handler = new RegistryHandler(HttpStatusCode.Created, "{}");
        var exit = await LoginCommand.InvokeAsync(["agents", "create", "--name", "Review", "--description", "Review", "--instructions-file", Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString()), "--access", "read-only"], handler);
        Assert.That(exit, Is.Not.Zero);
        Assert.That(stderr.ToString(), Does.Contain("Cannot read instructions file"));
        Assert.That(handler.Method, Is.Null);
    }

    [TestCase("invalid")]
    [TestCase("READ-ONLY")]
    public async Task InvalidAccessIsRejectedByParser(string access)
    {
        var handler = new RegistryHandler(HttpStatusCode.Created, "{}");
        var exit = await LoginCommand.InvokeAsync(["agents", "create", "--name", "Review", "--description", "Review", "--instructions-file", "unused", "--access", access], handler);
        Assert.That(exit, Is.Not.Zero);
        Assert.That(handler.Method, Is.Null);
    }

    private sealed class RegistryHandler(HttpStatusCode status, string response) : HttpMessageHandler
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
            Uri = request.RequestUri!.AbsoluteUri;
            Key = request.Headers.GetValues("x-functions-key").Single();
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);

            return new HttpResponseMessage(status)
            {
                Content = new StringContent(response)
            };
        }
    }
}
