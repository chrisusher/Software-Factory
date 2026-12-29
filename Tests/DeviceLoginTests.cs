using System.Text.Json;
using System.Net;
using System.Net.Http.Json;
using CLI;
using Shared.Authentication;
using Shared.Enums;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Moq;
using System.Security.Claims;
using NUnit.Framework;
using Services.Authentication;

namespace Tests;

[TestFixture]
public sealed class DeviceLoginTests
{
    private readonly TestClock clock = new();
    private MemoryStore store = null!;
    private DeviceLoginService service = null!;

    [SetUp]
    public void SetUp()
    {
        clock.Now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        store = new MemoryStore();
        service = new DeviceLoginService(store, clock);
    }

    [Test]
    public async Task Approve_CorrectCode_CreatesFourHourTokenForDevice()
    {
        var session = (await service.StartAsync("USER@example.com"))!;
        Assert.That(session.UserCode, Does.Match("^[0-9]{8}$"));
        Assert.That(session.ExpiresAt, Is.EqualTo(clock.Now.AddMinutes(10)));
        Assert.That((await service.PollAsync(session.DeviceCode)).Status, Is.EqualTo(DeviceLoginStatus.Pending));
        Assert.That(await service.ApproveAsync(session.UserCode), Is.True);

        var response = await service.PollAsync(session.DeviceCode);
        Assert.Multiple(() =>
        {
            Assert.That(response.Status, Is.EqualTo(DeviceLoginStatus.Approved));
            Assert.That(response.Token, Is.Not.Null.And.Length.EqualTo(64));
            Assert.That(response.ExpiresAt, Is.EqualTo(clock.Now.AddHours(4)));
            Assert.That(store.Tokens, Has.Count.EqualTo(1));
            Assert.That(store.Tokens[0].UserId, Is.EqualTo("user-1"));
            Assert.That(store.Tokens[0].Id, Is.EqualTo(DeviceLoginSecrets.HashSecret(response.Token!)));
            Assert.That(store.Tokens[0].TimeToLiveSeconds, Is.EqualTo(14400));
            Assert.That(JsonSerializer.Serialize(store.Sessions.Values.Single()), Does.Not.Contain(response.Token));
        });

        var wrongSecret = session.UserCode + "." + new string('A', 64);
        Assert.That((await service.PollAsync(wrongSecret)).Status, Is.EqualTo(DeviceLoginStatus.Invalid));
        Assert.That(await service.ApproveAsync(session.UserCode), Is.False);
        Assert.That((await service.PollAsync(session.DeviceCode)).Token, Is.EqualTo(response.Token));
        Assert.That(store.Tokens, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Approve_InvalidOrExpiredCode_RejectsRequest()
    {
        var session = (await service.StartAsync("user@example.com"))!;
        Assert.That(await service.ApproveAsync("123"), Is.False);
        Assert.That((await service.PollAsync("bad")).Status, Is.EqualTo(DeviceLoginStatus.Invalid));
        clock.Now = session.ExpiresAt;
        Assert.That(await service.ApproveAsync(session.UserCode), Is.False);
        Assert.That((await service.PollAsync(session.DeviceCode)).Status, Is.EqualTo(DeviceLoginStatus.Expired));
        Assert.That(store.Tokens, Is.Empty);
    }

    [Test]
    public void Serialize_DeviceLoginDocuments_UsesExpectedJsonNamesWithoutEtag()
    {
        var token = new LoginToken
        {
            Id = "hash",
            UserId = "user-1",
            ExpiresAt = clock.Now.AddHours(4),
            TimeToLiveSeconds = 14_400
        };
        using var tokenJson = JsonDocument.Parse(JsonSerializer.Serialize(token));
        Assert.Multiple(() =>
        {
            Assert.That(tokenJson.RootElement.GetProperty("id").GetString(), Is.EqualTo("hash"));
            Assert.That(tokenJson.RootElement.GetProperty("userId").GetString(), Is.EqualTo("user-1"));
            Assert.That(tokenJson.RootElement.GetProperty("ttl").GetInt32(), Is.EqualTo(14_400));
            Assert.That(tokenJson.RootElement.TryGetProperty("ExpiresAt", out _), Is.True);
        });

        var session = new DeviceLoginSession
        {
            Id = "code-hash",
            UserId = "user-1",
            DeviceSecretHash = "secret-hash",
            TokenHash = "token-hash",
            ExpiresAt = clock.Now.AddMinutes(10),
            ETag = "private-etag",
            TimeToLiveSeconds = 600
        };
        using var sessionJson = JsonDocument.Parse(JsonSerializer.Serialize(session));
        Assert.That(sessionJson.RootElement.TryGetProperty("_etag", out _), Is.False);
        Assert.That(sessionJson.RootElement.GetProperty("UserId").GetString(), Is.EqualTo("user-1"));
    }

    [Test]
    public async Task Start_UnknownAccount_DoesNotCreateSession()
    {
        Assert.That(await service.StartAsync("missing@example.com"), Is.Null);
        Assert.That(store.Sessions, Is.Empty);
        Assert.ThrowsAsync<ArgumentException>(async () => await service.StartAsync("invalid"));
    }

    [Test]
    public async Task Poll_ApprovalTokenWriteFailure_RepairsToken()
    {
        var session = (await service.StartAsync("user@example.com"))!;
        store.FailNextTokenWrite = true;
        Assert.ThrowsAsync<InvalidOperationException>(async () => await service.ApproveAsync(session.UserCode));
        Assert.That(store.Tokens, Is.Empty);
        clock.Now = clock.Now.AddMinutes(1);
        var poll = await service.PollAsync(session.DeviceCode);
        Assert.That(poll.Status, Is.EqualTo(DeviceLoginStatus.Approved));
        Assert.That(store.Tokens, Has.Count.EqualTo(1));
        Assert.That(store.Tokens[0].TimeToLiveSeconds, Is.EqualTo(14_340));
    }

    [Test]
    public async Task Approve_SimultaneousRequests_AllowsSingleWinner()
    {
        var session = (await service.StartAsync("user@example.com"))!;
        var first = await store.FindSessionAsync(DeviceLoginSecrets.HashSecret(session.UserCode), default);
        var second = await store.FindSessionAsync(DeviceLoginSecrets.HashSecret(session.UserCode), default);
        first!.ApprovedAt = clock.Now;
        second!.ApprovedAt = clock.Now;
        Assert.That(await store.ApproveSessionAsync(first, default), Is.True);
        Assert.That(await store.ApproveSessionAsync(second, default), Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    [NonParallelizable]
    public async Task Login_InteractiveOrDefaultOptions_DisplaysCodeAndStoresCredential(bool useDefaults)
    {
        clock.Now = DateTimeOffset.UtcNow;
        var directory = Path.Combine(Path.GetTempPath(), "aifactory-test-" + Guid.NewGuid().ToString("N"));
        var previousDirectory = Environment.GetEnvironmentVariable("AIFACTORY_CONFIG_DIR");
        var previousApi = Environment.GetEnvironmentVariable("AIFACTORY_API_URL");
        var previousWeb = Environment.GetEnvironmentVariable("AIFACTORY_WEB_URL");
        var previousOut = Console.Out;
        var output = new StringWriter();

        try
        {
            Environment.SetEnvironmentVariable("AIFACTORY_CONFIG_DIR", directory);
            Environment.SetEnvironmentVariable("AIFACTORY_API_URL", null);
            Environment.SetEnvironmentVariable("AIFACTORY_WEB_URL", null);
            Console.SetOut(output);
            var handler = new DeviceApiHandler(service);
            var exitCode = useDefaults
                ? await LoginCommand.InvokeLineAsync("login user@example.com", handler)
                : await LoginCommand.InvokeAsync(
                    ["login", "user@example.com", "--api-url", "https://api.example.test/", "--web-url", "https://app.example.test/frontend/"],
                    handler);
            Assert.That(exitCode, Is.Zero);
            var content = await File.ReadAllTextAsync(Path.Combine(directory, "credentials.json"));
            using var document = JsonDocument.Parse(content);
            var token = document.RootElement.GetProperty("Token").GetString();
            Assert.Multiple(() =>
            {
                Assert.That(output.ToString(), Does.Contain(useDefaults
                    ? "http://localhost:5133/frontend/device" : "https://app.example.test/frontend/device"));
                Assert.That(handler.ApiHost, Is.EqualTo(useDefaults ? "localhost" : "api.example.test"));
                Assert.That(handler.ApiPort, Is.EqualTo(useDefaults ? 7071 : 443));
                Assert.That(output.ToString(), Does.Contain(handler.Code));
                Assert.That(output.ToString(), Does.Not.Contain(token));
                Assert.That(store.Tokens.Single().Id, Is.EqualTo(DeviceLoginSecrets.HashSecret(token!)));
            });

            if (!OperatingSystem.IsWindows())
            {
                Assert.That(File.GetUnixFileMode(Path.Combine(directory, "credentials.json")),
                    Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
            }
        }
        finally
        {
            Console.SetOut(previousOut);
            Environment.SetEnvironmentVariable("AIFACTORY_CONFIG_DIR", previousDirectory);
            Environment.SetEnvironmentVariable("AIFACTORY_API_URL", previousApi);
            Environment.SetEnvironmentVariable("AIFACTORY_WEB_URL", previousWeb);

            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Test]
    [NonParallelizable]
    public async Task LoginInteractive_HelpOption_DisplaysHelpAndExits()
    {
        var previousIn = Console.In;
        var previousOut = Console.Out;
        var output = new StringWriter();

        try
        {
            Console.SetIn(new StringReader("help\nexit\n"));
            Console.SetOut(output);
            Assert.That(await InteractiveSession.RunAsync(), Is.Zero);
            Assert.That(output.ToString(), Does.Contain("aifactory>"));
            Assert.That(output.ToString(), Does.Contain("login"));
        }
        finally
        {
            Console.SetIn(previousIn);
            Console.SetOut(previousOut);
        }
    }

    private sealed class DeviceApiHandler(DeviceLoginService service) : HttpMessageHandler
    {
        private readonly API.Functions.DeviceLogin functions = new(service);
        private readonly FunctionContext context = CreateContext();
        public string Code { get; private set; } = string.Empty;
        public string? ApiHost
        {
            get; private set;
        }
        public int ApiPort
        {
            get; private set;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            ApiHost = request.RequestUri!.Host;
            ApiPort = request.RequestUri.Port;
            var body = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
            var input = new FakeRequest(context, body);
            HttpResponseData response;

            if (request.RequestUri!.AbsolutePath == "/api/device-login/start")
            {
                response = await functions.Start(input, cancellationToken);
                response.Body.Position = 0;
                var session = (await JsonSerializer.DeserializeAsync<StartDeviceLoginResponse>(response.Body,
                    new JsonSerializerOptions(JsonSerializerDefaults.Web), cancellationToken))!;
                Code = session.UserCode;

                return new HttpResponseMessage(response.StatusCode) { Content = JsonContent.Create(session with { PollIntervalSeconds = 1 }) };
            }

            if (request.RequestUri.AbsolutePath == "/api/device-login/poll")
            {
                var approval = new FakeRequest(context, JsonSerializer.SerializeToUtf8Bytes(new ApproveDeviceLoginRequest(Code)));
                var approvalResponse = await functions.Approve(approval, cancellationToken);
                Assert.That(approvalResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                response = await functions.Poll(input, cancellationToken);
                response.Body.Position = 0;
                using var buffer = new MemoryStream();
                await response.Body.CopyToAsync(buffer, cancellationToken);

                return new HttpResponseMessage(response.StatusCode) { Content = new ByteArrayContent(buffer.ToArray()) };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static FunctionContext CreateContext()
        {
            var mock = new Mock<FunctionContext>();
            mock.SetupProperty(context => context.Items, new Dictionary<object, object>());

            return mock.Object;
        }
    }

    private sealed class FakeRequest(FunctionContext context, byte[] body) : HttpRequestData(context)
    {
        public override Stream Body { get; } = new MemoryStream(body);
        public override HttpHeadersCollection Headers { get; } = new();
        public override IReadOnlyCollection<IHttpCookie> Cookies => [];
        public override Uri Url => new("https://api.example.test/");
        public override IEnumerable<ClaimsIdentity> Identities => [];
        public override string Method => "POST";
        public override HttpResponseData CreateResponse() => new FakeResponse(FunctionContext);
    }

    private sealed class FakeResponse(FunctionContext context) : HttpResponseData(context)
    {
        public override HttpStatusCode StatusCode
        {
            get; set;
        }
        public override HttpHeadersCollection Headers { get; set; } = new();
        public override Stream Body { get; set; } = new MemoryStream();
        public override HttpCookies Cookies => null!;
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now
        {
            get; set;
        }
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class MemoryStore : IDeviceLoginRepository
    {
        public Dictionary<string, DeviceLoginSession> Sessions { get; } = [];
        public List<LoginToken> Tokens { get; } = [];
        public bool FailNextTokenWrite
        {
            get; set;
        }

        public Task<AccountUser?> FindUserByEmailAsync(string email, CancellationToken cancellationToken) =>
            Task.FromResult<AccountUser?>(email.Equals("user@example.com", StringComparison.OrdinalIgnoreCase)
                ? new AccountUser { Id = "user-1", Email = "user@example.com" } : null);

        public Task<bool> CreateSessionAsync(DeviceLoginSession session, CancellationToken cancellationToken)
        {
            session.ETag = "1";

            return Task.FromResult(Sessions.TryAdd(session.Id, Clone(session)));
        }

        public Task<DeviceLoginSession?> FindSessionAsync(string id, CancellationToken cancellationToken) =>
            Task.FromResult(Sessions.TryGetValue(id, out var session) ? Clone(session) : null);

        public Task<bool> ApproveSessionAsync(DeviceLoginSession session, CancellationToken cancellationToken)
        {
            if (!Sessions.TryGetValue(session.Id, out var current) || current.ETag != session.ETag)
            {
                return Task.FromResult(false);
            }

            session.ETag = "2";
            Sessions[session.Id] = Clone(session);

            return Task.FromResult(true);
        }

        public Task EnsureTokenAsync(LoginToken token, CancellationToken cancellationToken)
        {
            if (FailNextTokenWrite)
            {
                FailNextTokenWrite = false;
                throw new InvalidOperationException("Simulated storage failure");
            }

            if (Tokens.All(existing => existing.Id != token.Id || existing.UserId != token.UserId))
            {
                Tokens.Add(token);
            }

            return Task.CompletedTask;
        }

        private static DeviceLoginSession Clone(DeviceLoginSession session)
        {
            var clone = JsonSerializer.Deserialize<DeviceLoginSession>(JsonSerializer.Serialize(session))!;
            clone.ETag = session.ETag;

            return clone;
        }
    }
}
