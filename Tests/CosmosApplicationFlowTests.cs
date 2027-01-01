using Shared.Organisations;
using Services.Users;
using Services.Organisations;
using Services.Database;
using API.Functions.Users;
using Shared.Users;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using API.Functions;
using API.Functions.ADO.WorkItems;
using API.Functions.Agents;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;
using Services.Agents;
using Services.Authentication;
using Services.WorkItems;
using Shared.Agents;
using Shared.Authentication;
using Shared.Enums;
using Shared.Interfaces;

namespace Tests;

public sealed partial class CosmosIntegrationTests
{
    [Test]
    public async Task UserFunctions_CrudPersistsUserAndOrganisationReference()
    {
        await using (var seed = NewContext())
        {
            seed.Organisations.Add(new Organisation
            {
                Id = "team",
                AzureDevOpsOrganisationUrl = "https://dev.azure.com/team"
            });
            await seed.SaveChangesAsync();
        }

        await using var context = NewContext();
        var registry = new AccountUserRegistry(new EfAccountUserRepository(context), new EfOrganisationRepository(context));
        var create = new CreateUser(registry);
        var list = new ListUsers(registry);
        var get = new GetUser(registry);
        var update = new UpdateUser(registry);
        var delete = new DeleteUser(registry);
        var initial = new AccountUser
        {
            Id = "user-1",
            Email = "user@example.com",
            OrganisationId = "team"
        };

        var created = await create.Run(Request(initial), default);
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var userId = ReadResponse<AccountUser>(created).Id;
        Assert.That(userId, Does.Match("\\A[A-Za-z0-9]{8}\\z"));
        Assert.That(ReadResponse<AccountUser[]>(await list.Run(Request(new object()), default)).Single().OrganisationId, Is.EqualTo("team"));
        Assert.That(ReadResponse<AccountUser>(await get.Run(Request(new object()), userId, default)).GitHubUsername, Is.Null);

        var changed = new AccountUser
        {
            Id = userId,
            Email = "new@example.com",
            OrganisationId = "team",
            GitHubUsername = "octocat"
        };
        Assert.That((await update.Run(Request(changed), userId, default)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await context.Users.AsNoTracking().SingleAsync(user => user.Id == userId)).GitHubUsername, Is.EqualTo("octocat"));

        changed.GitHubUsername = null;
        changed.Email = "newer@example.com";
        Assert.That((await update.Run(Request(changed), userId, default)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(ReadResponse<AccountUser>(await get.Run(Request(new object()), userId, default)).GitHubUsername, Is.EqualTo("octocat"));
        Assert.That((await delete.Run(Request(new object()), userId, default)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That((await get.Run(Request(new object()), userId, default)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task UserFunctions_DuplicateEmailsIgnoringCase_ReturnsConflictForCreateAndUpdate()
    {
        await using (var seed = NewContext())
        {
            seed.Organisations.Add(new Organisation
            {
                Id = "team",
                AzureDevOpsOrganisationUrl = "https://dev.azure.com/team"
            });
            seed.Users.AddRange(new AccountUser
            {
                Id = "first",
                Email = "user@example.com",
                OrganisationId = "team"
            }, new AccountUser
            {
                Id = "second",
                Email = "other@example.com",
                OrganisationId = "team"
            });
            await seed.SaveChangesAsync();
        }

        await using var context = NewContext();
        var registry = new AccountUserRegistry(new EfAccountUserRepository(context), new EfOrganisationRepository(context));
        var create = new CreateUser(registry);
        var update = new UpdateUser(registry);

        var duplicateCreate = await create.Run(Request(new AccountUser
        {
            Id = "third",
            Email = "USER@example.com",
            OrganisationId = "team",
            GitHubUsername = "third-user"
        }), default);
        var duplicateUpdate = await update.Run(Request(new AccountUser
        {
            Id = "second",
            Email = "USER@example.com",
            OrganisationId = "team",
            GitHubUsername = "second-user"
        }), "second", default);

        Assert.That(duplicateCreate.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(duplicateUpdate.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That((await registry.FindAsync("second", default))!.Email, Is.EqualTo("other@example.com"));
    }

    [Test]
    public async Task CliLogin_FunctionsAndCosmosFlow_PersistsCredential()
    {
        await using (var seed = NewContext())
        {
            seed.Users.Add(new AccountUser
            {
                Id = "cli-user",
                Email = "cli@example.com"
            });
            await seed.SaveChangesAsync();
        }
        var directory = Path.Combine(Path.GetTempPath(), "aifactory-cosmos-login-" + Guid.NewGuid().ToString("N"));
        var previousDirectory = Environment.GetEnvironmentVariable("AIFACTORY_CONFIG_DIR");
        var previousOutput = Console.Out;
        using var output = new StringWriter();

        try
        {
            Environment.SetEnvironmentVariable("AIFACTORY_CONFIG_DIR", directory);
            Console.SetOut(output);
            using var handler = new CosmosLoginHandler(this);
            var result = await CLI.LoginCommand.InvokeAsync(
                ["login", "cli@example.com", "--api-url", "https://api.example.test/", "--web-url", "https://app.example.test/frontend/"], handler);
            Assert.That(result, Is.Zero);
            using var credential = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(directory, "credentials.json")));
            var token = credential.RootElement.GetProperty("Token").GetString();
            await using var read = NewContext();
            var storedToken = await read.Tokens.AsNoTracking().SingleAsync();
            Assert.Multiple(() =>
            {
                Assert.That(storedToken.UserId, Is.EqualTo("cli-user"));
                Assert.That(storedToken.Id, Is.EqualTo(DeviceLoginSecrets.HashSecret(token!)));
                Assert.That(output.ToString(), Does.Contain(handler.UserCode));
                Assert.That(output.ToString(), Does.Not.Contain(token));
            });
        }
        finally
        {
            Console.SetOut(previousOutput);
            Environment.SetEnvironmentVariable("AIFACTORY_CONFIG_DIR", previousDirectory);

            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Test]
    public async Task DeviceLogin_IndependentFunctionRequests_PersistCompleteLogin()
    {
        var clock = new MutableClock();
        await using (var seed = NewContext())
        {
            seed.Users.Add(new AccountUser
            {
                Id = "user-1",
                Email = "User@example.com"
            });
            await seed.SaveChangesAsync();
        }

        StartDeviceLoginResponse start;
        await using (var context = NewContext())
        {
            var response = await DeviceFunctions(context, clock).Start(Request(new StartDeviceLoginRequest("USER@example.com")), default);
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            start = ReadResponse<StartDeviceLoginResponse>(response);
        }
        await using (var context = NewContext())
        {
            var response = await DeviceFunctions(context, clock).Poll(Request(new PollDeviceLoginRequest(start.DeviceCode)), default);
            Assert.That(ReadResponse<PollDeviceLoginResponse>(response).Status, Is.EqualTo(DeviceLoginStatus.Pending));
            var wrongSecret = start.UserCode + "." + new string('A', 64);
            response = await DeviceFunctions(context, clock).Poll(Request(new PollDeviceLoginRequest(wrongSecret)), default);
            Assert.That(ReadResponse<PollDeviceLoginResponse>(response).Status, Is.EqualTo(DeviceLoginStatus.Invalid));
        }
        clock.Now = clock.Now.AddMinutes(1);
        await using (var context = NewContext())
        {
            var response = await DeviceFunctions(context, clock).Approve(Request(new ApproveDeviceLoginRequest(start.UserCode)), default);
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }
        PollDeviceLoginResponse approved;
        await using (var context = NewContext())
        {
            var response = await DeviceFunctions(context, clock).Poll(Request(new PollDeviceLoginRequest(start.DeviceCode)), default);
            approved = ReadResponse<PollDeviceLoginResponse>(response);
            Assert.That(approved.Status, Is.EqualTo(DeviceLoginStatus.Approved));
            Assert.That(approved.ExpiresAt, Is.EqualTo(clock.Now.AddHours(4)));
            Assert.That(approved.Token, Has.Length.EqualTo(64));
        }
        await using (var context = NewContext())
        {
            var session = await context.DeviceSessions.AsNoTracking().SingleAsync();
            var token = await context.Tokens.AsNoTracking().SingleAsync();
            Assert.Multiple(() =>
            {
                Assert.That(session.Id, Is.EqualTo(DeviceLoginSecrets.HashSecret(start.UserCode)));
                Assert.That(session.DeviceSecretHash, Is.EqualTo(DeviceLoginSecrets.HashSecret(start.DeviceCode.Split('.')[1])));
                Assert.That(token.Id, Is.EqualTo(DeviceLoginSecrets.HashSecret(approved.Token!)));
                Assert.That(token.UserId, Is.EqualTo("user-1"));
                Assert.That(token.TimeToLiveSeconds, Is.EqualTo(14_400));
            });
            clock.Now = clock.Now.AddMinutes(1);
            var response = await DeviceFunctions(context, clock).Poll(Request(new PollDeviceLoginRequest(start.DeviceCode)), default);
            Assert.That(ReadResponse<PollDeviceLoginResponse>(response).Token, Is.EqualTo(approved.Token));
            Assert.That((await context.Tokens.AsNoTracking().SingleAsync()).ExpiresAt, Is.EqualTo(token.ExpiresAt));
        }
    }

    [Test]
    public async Task DeviceApproval_UnknownAmbiguousOrExpiredAccount_DoesNotCreateToken()
    {
        var clock = new MutableClock();
        await using var context = NewContext();
        context.Users.AddRange(new AccountUser
        {
            Id = "one",
            Email = "a@example.com"
        }, new AccountUser
        {
            Id = "two",
            Email = "A@example.com"
        });
        await context.SaveChangesAsync();
        var service = new DeviceLoginService(new EfDeviceLoginRepository(context), clock);
        Assert.That(await service.StartAsync("missing@example.com"), Is.Null);
        Assert.ThrowsAsync<InvalidOperationException>(async () => await service.StartAsync("a@example.com"));
        context.Users.Remove(await context.Users.SingleAsync(x => x.Id == "two"));
        await context.SaveChangesAsync();
        var start = (await service.StartAsync("a@example.com"))!;
        clock.Now = start.ExpiresAt;
        Assert.That(await service.ApproveAsync(start.UserCode), Is.False);
        Assert.That((await service.PollAsync(start.DeviceCode)).Status, Is.EqualTo(DeviceLoginStatus.Expired));
        Assert.That(await context.Tokens.CountAsync(), Is.Zero);
    }

    [Test]
    public async Task DeviceApproval_ConcurrentRequests_CreatesSingleTokenForWinner()
    {
        var clock = new MutableClock();
        await using (var context = NewContext())
        {
            context.Users.Add(new AccountUser
            {
                Id = "user",
                Email = "user@example.com"
            });
            await context.SaveChangesAsync();
        }
        await using var startContext = NewContext();
        var start = (await new DeviceLoginService(new EfDeviceLoginRepository(startContext), clock).StartAsync("user@example.com"))!;
        await using var firstContext = NewContext();
        await using var secondContext = NewContext();
        var first = new DeviceLoginService(new EfDeviceLoginRepository(firstContext), clock);
        var second = new DeviceLoginService(new EfDeviceLoginRepository(secondContext), clock);
        var results = await Task.WhenAll(first.ApproveAsync(start.UserCode), second.ApproveAsync(start.UserCode));
        Assert.That(results.Count(value => value), Is.EqualTo(1));
        await using var readContext = NewContext();
        Assert.That(await readContext.Tokens.CountAsync(), Is.EqualTo(1));
        Assert.That((await new DeviceLoginService(new EfDeviceLoginRepository(readContext), clock).PollAsync(start.DeviceCode)).Status, Is.EqualTo(DeviceLoginStatus.Approved));
    }

    [Test]
    public async Task DevicePoll_TokenWriteFailure_RepairsTokenWithoutExtendingExpiry()
    {
        var clock = new MutableClock();
        await using var context = NewContext();
        context.Users.Add(new AccountUser
        {
            Id = "user",
            Email = "user@example.com"
        });
        await context.SaveChangesAsync();
        var underlying = new EfDeviceLoginRepository(context);
        var service = new DeviceLoginService(new FailOneTokenWrite(underlying), clock);
        var start = (await service.StartAsync("user@example.com"))!;
        Assert.ThrowsAsync<IOException>(async () => await service.ApproveAsync(start.UserCode));
        Assert.That(await context.Tokens.CountAsync(), Is.Zero);
        clock.Now = clock.Now.AddMinutes(1);
        await using var freshContext = NewContext();
        var poll = await new DeviceLoginService(new EfDeviceLoginRepository(freshContext), clock).PollAsync(start.DeviceCode);
        var token = await freshContext.Tokens.AsNoTracking().SingleAsync();
        Assert.Multiple(() =>
        {
            Assert.That(poll.Status, Is.EqualTo(DeviceLoginStatus.Approved));
            Assert.That(token.TimeToLiveSeconds, Is.EqualTo(14_340));
            Assert.That(token.ExpiresAt, Is.EqualTo(clock.Now.AddMinutes(-1).AddHours(4)));
        });
    }

    [Test]
    public async Task AgentFunctions_PersistedDefinitions_CreatesListsAndValidatesAgents()
    {
        var store = new InstructionsStore();
        string reviewerId;
        await using (var context = NewContext())
        {
            var functions = AgentFunctions(context, store);
            var created = await functions.Create(Request(Definition("reviewer", ["implementer"])), default);
            Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            reviewerId = ReadResponse<AgentDefinition>(created).Id;
            var duplicate = await functions.Create(Request(Definition("reviewer", [])), default);
            Assert.That(duplicate.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            Assert.That(ReadResponse<AgentDefinition>(duplicate).Id, Is.Not.EqualTo(reviewerId));
            var invalid = await functions.Create(Request(Definition("bad", ["missing"])), default);
            Assert.That(invalid.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        }
        await using (var context = NewContext())
        {
            var functions = AgentFunctions(context, store);
            var qaResponse = await functions.Create(Request(Definition("qa", [reviewerId])), default);
            Assert.That(qaResponse.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            var qaId = ReadResponse<AgentDefinition>(qaResponse).Id;
            var list = ReadResponse<AgentDefinition[]>(await functions.List(Request(new
            {
            }), default));
            Assert.That(list, Has.Length.EqualTo(5));
            Assert.That(list.Select(agent => agent.Id), Does.Contain(reviewerId).And.Contain(qaId));
            Assert.That(list.Single(agent => agent.Id == reviewerId).Instructions, Is.EqualTo("Inspect changes"));
            var documents = await context.AgentDefinitions.AsNoTracking().ToListAsync();
            Assert.That(documents, Has.Count.EqualTo(3));
            Assert.That(documents.All(agent => agent.Instructions.Length == 0 && store.Items.ContainsKey(agent.InstructionsBlobPath!)), Is.True);
        }
    }

    [Test]
    public async Task AgentCreation_ConcurrentRequests_PersistsWinningInstructionsOnly()
    {
        var store = new InstructionsStore(barrier: true);
        await using var firstContext = NewContext();
        await using var secondContext = NewContext();
        var first = new AgentRegistry(new EfAgentDefinitionRepository(firstContext), store);
        var second = new AgentRegistry(new EfAgentDefinitionRepository(secondContext), store);
        var results = await Task.WhenAll(first.CreateAsync(Definition("reviewer", []), default), second.CreateAsync(Definition("reviewer", []), default));
        Assert.That(results.Select(result => result.Status), Is.All.EqualTo(AgentCreationStatus.Created));
        await using var readContext = NewContext();
        var documents = await readContext.AgentDefinitions.AsNoTracking().ToListAsync();
        Assert.That(documents, Has.Count.EqualTo(2));
        Assert.That(store.Items.Count, Is.EqualTo(2));
        Assert.That(documents.All(document => store.Items.ContainsKey(document.InstructionsBlobPath!)), Is.True);
        var listed = await new AgentRegistry(new EfAgentDefinitionRepository(readContext), store).ListAsync(default);
        Assert.That(listed.Count(agent => agent.Instructions == "Inspect changes"), Is.EqualTo(2));
    }

    [Test]
    public async Task Webhook_DuplicateRevisionScopedRequests_QueuesOnceAndPersistsHandoffs()
    {
        var handler = new PipelineHandler();
        var configuration = WebhookConfiguration();
        using var initial = WebhookPayload("", "ai-factory", 10);
        using var handoff = WebhookPayload("ai-factory; ai-factory:planner", "ai-factory; ai-factory:implementer", 11);
        await using (var context = NewContext())
        {
            var function = WebhookFunction(context, handler, configuration);
            Assert.That((await function.Run(Request(initial.RootElement, authorized: false), default)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That((await function.Run(Request(initial.RootElement, authorized: true), default)).StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        }
        await using (var context = NewContext())
        {
            var function = WebhookFunction(context, handler, configuration);
            Assert.That((await function.Run(Request(initial.RootElement, authorized: true), default)).StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
            Assert.That((await function.Run(Request(handoff.RootElement, authorized: true), default)).StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
            Assert.That((await function.Run(Request(handoff.RootElement, authorized: true), default)).StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
            Assert.That(await context.WorkItemClaims.CountAsync(), Is.EqualTo(2));
        }
        Assert.That(handler.Bodies.Count, Is.EqualTo(2));
        using var initialBody = JsonDocument.Parse(handler.Bodies.ToArray()[0]);
        using var handoffBody = JsonDocument.Parse(handler.Bodies.ToArray()[1]);
        Assert.That(initialBody.RootElement.GetProperty("templateParameters").GetProperty("agentId").GetString(), Is.EqualTo("planner"));
        Assert.That(handoffBody.RootElement.GetProperty("templateParameters").GetProperty("agentId").GetString(), Is.EqualTo("implementer"));
        Assert.That(handoffBody.RootElement.GetProperty("templateParameters").GetProperty("handoffRevision").GetString(), Is.EqualTo("11"));
    }

    [Test]
    public async Task Webhook_QueueFailure_PreservesClaimAndDoesNotRetry()
    {
        var handler = new PipelineHandler
        {
            Status = HttpStatusCode.ServiceUnavailable
        };
        var configuration = WebhookConfiguration();
        using var payload = WebhookPayload("", "ai-factory", 10);
        await using (var context = NewContext())
        {
            var function = WebhookFunction(context, handler, configuration);
            Assert.That((await function.Run(Request(payload.RootElement, authorized: true), default)).StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError));
        }
        await using (var context = NewContext())
        {
            var function = WebhookFunction(context, handler, configuration);
            Assert.That((await function.Run(Request(payload.RootElement, authorized: true), default)).StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
            Assert.That(await context.WorkItemClaims.CountAsync(), Is.EqualTo(1));
        }
        Assert.That(handler.Bodies.Count, Is.EqualTo(1));
    }

    [Test]
    public async Task Webhook_ConcurrentDeliveries_QueuesOnce()
    {
        var handler = new PipelineHandler();
        var configuration = WebhookConfiguration();
        using var payload = WebhookPayload("", "ai-factory", 10);
        await using var first = NewContext();
        await using var second = NewContext();
        var responses = await Task.WhenAll(
            WebhookFunction(first, handler, configuration).Run(Request(payload.RootElement, authorized: true), default),
            WebhookFunction(second, handler, configuration).Run(Request(payload.RootElement, authorized: true), default));
        Assert.That(responses.Select(response => response.StatusCode), Is.All.EqualTo(HttpStatusCode.Accepted));
        Assert.That(handler.Bodies.Count, Is.EqualTo(1));
        await using var read = NewContext();
        Assert.That(await read.WorkItemClaims.CountAsync(), Is.EqualTo(1));
    }

    private static DeviceLogin DeviceFunctions(Services.Database.DatabaseContext context, TimeProvider clock) =>
        new(new DeviceLoginService(new EfDeviceLoginRepository(context), clock));

    private static AgentRegistryFunctions AgentFunctions(Services.Database.DatabaseContext context, IAgentInstructionsStore store) =>
        new(new AgentRegistry(new EfAgentDefinitionRepository(context), store));

    private static AgentDefinition Definition(string id, string[] targets) => new()
    {
        Id = id,
        Description = "Review changes",
        Instructions = "Inspect changes",
        WorkspaceAccessMode = AgentDefinition.ReadOnly,
        AllowedHandoffTargets = targets
    };

    private static IConfiguration WebhookConfiguration() => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["AdoWebhook:Organization"] = "org",
        ["AdoWebhook:ProjectId"] = "project",
        ["AdoWebhook:PipelineId"] = "42",
        ["AdoWebhook:Pat"] = "pipeline-pat",
        ["AdoWebhook:Username"] = "webhook",
        ["AdoWebhook:Password"] = "secret"
    }).Build();

    private static WorkItemUpdated WebhookFunction(Services.Database.DatabaseContext context, PipelineHandler handler, IConfiguration configuration)
    {
        var clients = new Mock<IHttpClientFactory>();
        clients.Setup(factory => factory.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(handler, false));
        var workflow = new WorkItemTriggerService(new EfWorkItemClaimRepository(context));
        var provider = new AzureDevOpsWorkItemProvider(workflow, clients.Object, configuration);

        return new WorkItemUpdated(provider, configuration, NullLogger<WorkItemUpdated>.Instance);
    }

    private static JsonDocument WebhookPayload(string oldTags, string newTags, int revision) => JsonDocument.Parse(JsonSerializer.Serialize(new
    {
        eventType = "workitem.updated",
        resourceContainers = new
        {
            project = new
            {
                id = "project"
            }
        },
        resource = new
        {
            workItemId = 123,
            rev = revision,
            fields = new Dictionary<string, object>
            {
                ["System.Tags"] = new
                {
                    oldValue = oldTags,
                    newValue = newTags
                }
            }
        }
    }));

    private static HttpRequestData Request(object body, bool authorized = false)
    {
        var context = new Mock<FunctionContext>();
        context.SetupProperty(value => value.Items, new Dictionary<object, object>());
        var request = new TestRequest(context.Object, JsonSerializer.SerializeToUtf8Bytes(body, new JsonSerializerOptions(JsonSerializerDefaults.Web)));

        if (authorized)
        {
            request.Headers.Add("Authorization", "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("webhook:secret")));
        }

        return request;
    }

    private static T ReadResponse<T>(HttpResponseData response)
    {
        response.Body.Position = 0;

        return JsonSerializer.Deserialize<T>(response.Body, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }

    private sealed class TestRequest(FunctionContext context, byte[] body) : HttpRequestData(context)
    {
        public override Stream Body { get; } = new MemoryStream(body);
        public override HttpHeadersCollection Headers { get; } = new();
        public override IReadOnlyCollection<IHttpCookie> Cookies => [];
        public override Uri Url => new("https://example.test/");
        public override IEnumerable<ClaimsIdentity> Identities => [];
        public override string Method => "POST";
        public override HttpResponseData CreateResponse() => new TestResponse(FunctionContext);
    }

    private sealed class TestResponse(FunctionContext context) : HttpResponseData(context)
    {
        public override HttpStatusCode StatusCode
        {
            get; set;
        }
        public override HttpHeadersCollection Headers { get; set; } = new();
        public override Stream Body { get; set; } = new MemoryStream();
        public override HttpCookies Cookies => null!;
    }

    private sealed class MutableClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FailOneTokenWrite(IDeviceLoginRepository inner) : IDeviceLoginRepository
    {
        private bool failed;
        public Task<AccountUser?> FindUserByEmailAsync(string email, CancellationToken token) => inner.FindUserByEmailAsync(email, token);
        public Task<bool> CreateSessionAsync(DeviceLoginSession session, CancellationToken token) => inner.CreateSessionAsync(session, token);
        public Task<DeviceLoginSession?> FindSessionAsync(string id, CancellationToken token) => inner.FindSessionAsync(id, token);
        public Task<bool> ApproveSessionAsync(DeviceLoginSession session, CancellationToken token) => inner.ApproveSessionAsync(session, token);
        public Task EnsureTokenAsync(LoginToken value, CancellationToken token)
        {
            if (!failed)
            {
                failed = true;
                throw new IOException("Injected token write failure");
            }

            return inner.EnsureTokenAsync(value, token);
        }
    }

    private sealed class InstructionsStore(bool barrier = false) : IAgentInstructionsStore
    {
        private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int writes;
        public ConcurrentDictionary<string, string> Items { get; } = new();
        public async Task WriteAsync(string path, string instructions, CancellationToken token)
        {
            Items[path] = instructions;

            if (barrier)
            {
                if (Interlocked.Increment(ref writes) == 2)
                {
                    ready.TrySetResult();
                }
                await ready.Task.WaitAsync(TimeSpan.FromSeconds(20), token);
            }
        }
        public Task<string> ReadAsync(string path, CancellationToken token) => Task.FromResult(Items[path]);
        public Task DeleteAsync(string path, CancellationToken token)
        {
            Items.TryRemove(path, out _);

            return Task.CompletedTask;
        }
    }

    private sealed class PipelineHandler : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public ConcurrentQueue<string> Bodies { get; } = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Bodies.Enqueue(await request.Content!.ReadAsStringAsync(cancellationToken));

            return new HttpResponseMessage(Status);
        }
    }

    private sealed class CosmosLoginHandler(CosmosIntegrationTests fixture) : HttpMessageHandler
    {
        public string UserCode { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await using var context = fixture.NewContext();
            var functions = DeviceFunctions(context, TimeProvider.System);
            var body = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
            var functionContext = new Mock<FunctionContext>();
            functionContext.SetupProperty(value => value.Items, new Dictionary<object, object>());

            if (request.RequestUri!.AbsolutePath == "/api/device-login/start")
            {
                var response = await functions.Start(new TestRequest(functionContext.Object, body), cancellationToken);
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                var start = ReadResponse<StartDeviceLoginResponse>(response);
                UserCode = start.UserCode;

                return new HttpResponseMessage(response.StatusCode)
                {
                    Content = JsonContent.Create(start with
                    {
                        PollIntervalSeconds = 1
                    })
                };
            }

            if (request.RequestUri.AbsolutePath == "/api/device-login/poll")
            {
                var approval = await functions.Approve(Request(new ApproveDeviceLoginRequest(UserCode)), cancellationToken);
                Assert.That(approval.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                var response = await functions.Poll(new TestRequest(functionContext.Object, body), cancellationToken);
                response.Body.Position = 0;
                using var buffer = new MemoryStream();
                await response.Body.CopyToAsync(buffer, cancellationToken);

                return new HttpResponseMessage(response.StatusCode)
                {
                    Content = new ByteArrayContent(buffer.ToArray())
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }
}
