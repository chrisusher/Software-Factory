using Shared.Users;
using System.Net;
using System.Text.Json;
using Microsoft.Azure.Cosmos;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NUnit.Framework;
using Services.Agents;
using Services.Authentication;
using Services.Database;
using Services.WorkItems;
using Shared.Agents;
using Testcontainers.CosmosDb;

namespace Tests;

[TestFixture]
[Category("CosmosIntegration")]
[NonParallelizable]
public sealed partial class CosmosIntegrationTests
{
    private CosmosDbContainer? emulator;
    private CosmosClient? client;
    private DbContextOptions<DatabaseContext>? options;
    private string databaseName = "";
    private string endpoint = "";

    [OneTimeSetUp]
    public async Task StartEmulator()
    {
        if (Environment.GetEnvironmentVariable("AIFACTORY_RUN_COSMOS_TESTS") == "0")
        {
            Assert.Ignore("AIFACTORY_RUN_COSMOS_TESTS=0 disables the Docker-backed Cosmos integration tests.");
        }

        var image = Environment.GetEnvironmentVariable("AIFACTORY_COSMOS_IMAGE")
            ?? "mcr.microsoft.com/cosmosdb/linux/azure-cosmos-emulator@sha256:db53613dae19d0a3d5ad50688d14aa6e957af082dafea56b52e1bd3a6b3f1406";
        emulator = new CosmosDbBuilder(image).Build();
        await emulator.StartAsync();
        // The vNext emulator uses HTTP and gateway mode. The SDK expects an HTTPS
        // endpoint, so the module's handler routes requests to this container only.
        endpoint = new UriBuilder(emulator.GetAccountEndpoint())
        {
            Scheme = Uri.UriSchemeHttps
        }.Uri.ToString();
        client = new CosmosClient(endpoint, CosmosDbBuilder.DefaultAccountKey, new CosmosClientOptions
        {
            ConnectionMode = ConnectionMode.Gateway,
            LimitToEndpoint = true,
            HttpClientFactory = () => emulator!.HttpClient
        });
    }

    [SetUp]
    public async Task CreateDatabase()
    {
        databaseName = "aifactory-tests-" + Guid.NewGuid().ToString("N");
        options = new DbContextOptionsBuilder<DatabaseContext>()
            .UseCosmos(endpoint, CosmosDbBuilder.DefaultAccountKey, databaseName,
                cosmos => cosmos.ConnectionMode(ConnectionMode.Gateway).LimitToEndpoint().HttpClientFactory(() => emulator!.HttpClient))
            .Options;
        await using var context = NewContext();
        await context.Database.EnsureCreatedAsync();
    }

    [TearDown]
    public async Task DeleteDatabase()
    {
        if (client is not null && databaseName.Length > 0)
        {
            try
            {
                await client.GetDatabase(databaseName).DeleteAsync();
            }
            catch (CosmosException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
            {
                // Setup may have failed before the database was created.
            }
        }
        databaseName = "";
    }

    [OneTimeTearDown]
    public async Task StopEmulator()
    {
        client?.Dispose();

        if (emulator is not null)
        {
            await emulator.DisposeAsync();
        }
    }

    [Test]
    public async Task DeviceSession_ExpectedDocumentAndStaleApproval_RejectsStaleApproval()
    {
        var id = Guid.NewGuid().ToString("N");
        await using var firstContext = NewContext();
        var firstRepository = new EfDeviceLoginRepository(firstContext);
        firstContext.Users.Add(new AccountUser
        {
            Id = id,
            Email = "User@Example.com",
            GitHubUsername = "octocat"
        });
        await firstContext.SaveChangesAsync();
        Assert.That((await firstRepository.FindUserByEmailAsync("user@example.com", default))?.Id, Is.EqualTo(id));
        var users = client!.GetContainer(databaseName, "Users");
        using (var userResponse = await users.ReadItemStreamAsync(id, new PartitionKey(id)))
        {
            using var userJson = await JsonDocument.ParseAsync(userResponse.Content);
            Assert.That(userJson.RootElement.GetProperty(nameof(AccountUser.GitHubUsername)).GetString(), Is.EqualTo("octocat"));
        }
        var session = new DeviceLoginSession
        {
            Id = id,
            UserId = id,
            DeviceSecretHash = "device-hash",
            TokenHash = "token-hash",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(10),
            TimeToLiveSeconds = 600
        };
        Assert.That(await firstRepository.CreateSessionAsync(session, default), Is.True);
        Assert.That(await firstRepository.CreateSessionAsync(session, default), Is.False);
        var sessions = client!.GetContainer(databaseName, "DeviceSessions");
        using var response = await sessions.ReadItemStreamAsync(id, new PartitionKey(id));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var json = await JsonDocument.ParseAsync(response.Content);
        Assert.Multiple(() =>
        {
            Assert.That(json.RootElement.GetProperty("id").GetString(), Is.EqualTo(id));
            Assert.That(json.RootElement.GetProperty("UserId").GetString(), Is.EqualTo(id));
            Assert.That(json.RootElement.GetProperty("DeviceSecretHash").GetString(), Is.EqualTo("device-hash"));
            Assert.That(json.RootElement.GetProperty("ttl").GetInt32(), Is.EqualTo(600));
            Assert.That(json.RootElement.TryGetProperty("ETag", out _), Is.False);
        });
        using var wrongPartition = await sessions.ReadItemStreamAsync(id, new PartitionKey("wrong"));
        Assert.That(wrongPartition.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        await using var secondContext = NewContext();
        var secondRepository = new EfDeviceLoginRepository(secondContext);
        var first = (await firstRepository.FindSessionAsync(id, default))!;
        var stale = (await secondRepository.FindSessionAsync(id, default))!;
        Assert.That(first.ETag, Is.Not.Null.And.Not.Empty);
        first.ApprovedAt = DateTimeOffset.UtcNow;
        stale.ApprovedAt = first.ApprovedAt.Value.AddSeconds(1);
        Assert.That(await firstRepository.ApproveSessionAsync(first, default), Is.True);
        Assert.That(await secondRepository.ApproveSessionAsync(stale, default), Is.False);
        Assert.That((await secondRepository.FindSessionAsync(id, default))!.ApprovedAt, Is.EqualTo(first.ApprovedAt));
    }

    [Test]
    public async Task LoginTokens_UserPartitionAndExpiry_PersistCorrectly()
    {
        var id = Guid.NewGuid().ToString("N");
        var expiry = DateTimeOffset.UtcNow.AddHours(2);
        await using var context = NewContext();
        var repository = new EfDeviceLoginRepository(context);
        await repository.EnsureTokenAsync(new LoginToken
        {
            Id = id,
            UserId = "user-a",
            ExpiresAt = expiry,
            TimeToLiveSeconds = 100
        }, default);
        await repository.EnsureTokenAsync(new LoginToken
        {
            Id = id,
            UserId = "user-a",
            ExpiresAt = expiry.AddHours(1),
            TimeToLiveSeconds = 200
        }, default);
        await repository.EnsureTokenAsync(new LoginToken
        {
            Id = id,
            UserId = "user-b",
            ExpiresAt = expiry,
            TimeToLiveSeconds = 100
        }, default);
        var tokens = client!.GetContainer(databaseName, "Tokens");
        using var first = await tokens.ReadItemStreamAsync(id, new PartitionKey("user-a"));
        using var second = await tokens.ReadItemStreamAsync(id, new PartitionKey("user-b"));
        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var json = await JsonDocument.ParseAsync(first.Content);
        Assert.Multiple(() =>
        {
            Assert.That(json.RootElement.GetProperty("userId").GetString(), Is.EqualTo("user-a"));
            Assert.That(json.RootElement.GetProperty("ttl").GetInt32(), Is.EqualTo(100));
            Assert.That(json.RootElement.GetProperty("ExpiresAt").GetDateTimeOffset(), Is.EqualTo(expiry));
        });
        Assert.That((await tokens.ReadContainerAsync()).Resource.DefaultTimeToLive, Is.EqualTo(14_400));
    }

    [Test]
    public async Task DeviceSession_ExpiredDocument_CosmosTtlRemovesSession()
    {
        var id = Guid.NewGuid().ToString("N");
        await using var context = NewContext();
        var repository = new EfDeviceLoginRepository(context);
        Assert.That(await repository.CreateSessionAsync(new DeviceLoginSession
        {
            Id = id,
            UserId = "user",
            DeviceSecretHash = "secret",
            TokenHash = "token",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(1),
            TimeToLiveSeconds = 2
        }, default), Is.True);
        var sessions = client!.GetContainer(databaseName, "DeviceSessions");
        Assert.That((await sessions.ReadContainerAsync()).Resource.DefaultTimeToLive, Is.EqualTo(600));
        var deadline = DateTime.UtcNow.AddSeconds(90);

        while (DateTime.UtcNow < deadline)
        {
            using var response = await sessions.ReadItemStreamAsync(id, new PartitionKey(id));

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return;
            }
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            await Task.Delay(TimeSpan.FromSeconds(2));
        }
        Assert.Fail("The session was not removed by Cosmos TTL within 90 seconds.");
    }

    [Test]
    public async Task AgentDefinitionsAndWorkItemClaims_PersistedData_RejectsDuplicates()
    {
        var id = Guid.NewGuid().ToString("N");
        await using var firstContext = NewContext();
        await using var secondContext = NewContext();
        var firstAgents = new EfAgentDefinitionRepository(firstContext);
        var secondAgents = new EfAgentDefinitionRepository(secondContext);
        AgentDefinition NewAgent() => new()
        {
            Id = id,
            Description = "Cosmos test",
            Instructions = "not stored in Cosmos",
            InstructionsBlobPath = "agents/test.txt",
            WorkspaceAccessMode = AgentDefinition.ReadOnly,
            AllowedHandoffTargets = ["implementer"]
        };
        Assert.That(await firstAgents.TryCreateAsync(NewAgent(), default), Is.True);
        Assert.That(await secondAgents.TryCreateAsync(NewAgent(), default), Is.False);
        var saved = (await secondAgents.ListAsync(default)).Single(agent => agent.Id == id);
        Assert.Multiple(() =>
        {
            Assert.That(saved.InstructionsBlobPath, Is.EqualTo("agents/test.txt"));
            Assert.That(saved.Instructions, Is.Empty);
            Assert.That(saved.AllowedHandoffTargets, Is.EqualTo(new[] { "implementer" }));
        });
        using var document = await client!.GetContainer(databaseName, "AgentDefinitions").ReadItemStreamAsync(id, new PartitionKey(id));
        Assert.That(document.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var json = await JsonDocument.ParseAsync(document.Content);
        Assert.That(json.RootElement.TryGetProperty("Instructions", out _), Is.False);
        var reference = new WorkItemReference("ado", "org", "project", id);
        var firstClaims = new EfWorkItemClaimRepository(firstContext);
        var secondClaims = new EfWorkItemClaimRepository(secondContext);
        Assert.That(await firstClaims.TryClaimAsync(reference, default), Is.True);
        Assert.That(await secondClaims.TryClaimAsync(reference, default), Is.False);
        var claim = await secondContext.WorkItemClaims.AsNoTracking().SingleAsync(claim => claim.ProviderId == "ado" && claim.Id != "");
        using var storedClaim = await client.GetContainer(databaseName, "WorkItemClaims").ReadItemStreamAsync(claim.Id, new PartitionKey("ado"));
        Assert.That(storedClaim.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    private DatabaseContext NewContext(params IInterceptor[] interceptors)
    {
        var configuredOptions = options ?? throw new InvalidOperationException("Cosmos is not initialized.");
        var builder = new DbContextOptionsBuilder<DatabaseContext>(configuredOptions);

        if (interceptors.Length > 0)
        {
            builder.AddInterceptors(interceptors);
        }

        return new DatabaseContext(builder.Options);
    }
}
