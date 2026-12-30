using Shared.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Services.Authentication;
using Services.Database;
using Services.WorkItems;

namespace Tests;

[TestFixture]
public sealed class EfDeviceLoginRepositoryTests
{
    [Test]
    public void CosmosModelMatchesExistingDocumentsAndConcurrencyRequirements()
    {
        var options = new DbContextOptionsBuilder<DatabaseContext>()
            .UseCosmos("https://localhost:8081", Convert.ToBase64String(new byte[64]), "test")
            .Options;
        using var context = new DatabaseContext(options);
        var model = context.GetService<IDesignTimeModel>().Model;
        var user = model.FindEntityType(typeof(AccountUser))!;
        var session = model.FindEntityType(typeof(DeviceLoginSession))!;
        var token = model.FindEntityType(typeof(LoginToken))!;
        var claim = model.FindEntityType(typeof(WorkItemClaim))!;
        var provider = model.FindEntityType(typeof(WorkItemProvider))!;

        Assert.Multiple(() =>
        {
            Assert.That(user.GetContainer(), Is.EqualTo("Users"));
            Assert.That(user.GetPartitionKeyPropertyNames(), Is.EqualTo(new[] { nameof(AccountUser.Id) }));
            Assert.That(user.FindProperty(nameof(AccountUser.OrganisationId))!.GetJsonPropertyName(), Is.EqualTo(nameof(AccountUser.OrganisationId)));
            Assert.That(user.FindProperty(nameof(AccountUser.Id))!.GetJsonPropertyName(), Is.EqualTo("id"));
            Assert.That(user.FindProperty(nameof(AccountUser.Email))!.GetJsonPropertyName(), Is.EqualTo("Email"));
            Assert.That(user.FindProperty(nameof(AccountUser.GitHubUsername))!.GetJsonPropertyName(), Is.EqualTo(nameof(AccountUser.GitHubUsername)));
            Assert.That(session.GetContainer(), Is.EqualTo("DeviceSessions"));
            Assert.That(session.FindProperty(nameof(DeviceLoginSession.UserId))!.GetJsonPropertyName(), Is.EqualTo("UserId"));
            Assert.That(session.FindProperty(nameof(DeviceLoginSession.DeviceSecretHash))!.GetJsonPropertyName(), Is.EqualTo("DeviceSecretHash"));
            Assert.That(session.FindProperty(nameof(DeviceLoginSession.ExpiresAt))!.GetJsonPropertyName(), Is.EqualTo("ExpiresAt"));
            Assert.That(session.FindProperty(nameof(DeviceLoginSession.Id))!.GetJsonPropertyName(), Is.EqualTo("id"));
            Assert.That(session.FindProperty(nameof(DeviceLoginSession.TokenHash))!.GetJsonPropertyName(), Is.EqualTo("TokenHash"));
            Assert.That(session.GetPartitionKeyPropertyNames(), Is.EqualTo(new[] { nameof(DeviceLoginSession.Id) }));
            Assert.That(session.GetDefaultTimeToLive(), Is.EqualTo(600));
            Assert.That(session.FindProperty(nameof(DeviceLoginSession.ETag))!.IsConcurrencyToken, Is.True);
            Assert.That(session.FindProperty(nameof(DeviceLoginSession.ETag))!.GetJsonPropertyName(), Is.EqualTo("_etag"));
            Assert.That(session.FindProperty(nameof(DeviceLoginSession.TimeToLiveSeconds))!.GetJsonPropertyName(), Is.EqualTo("ttl"));
            Assert.That(token.GetContainer(), Is.EqualTo("Tokens"));
            Assert.That(token.FindProperty(nameof(LoginToken.ExpiresAt))!.GetJsonPropertyName(), Is.EqualTo("ExpiresAt"));
            Assert.That(token.FindProperty(nameof(LoginToken.Id))!.GetJsonPropertyName(), Is.EqualTo("id"));
            Assert.That(token.FindProperty(nameof(LoginToken.UserId))!.GetJsonPropertyName(), Is.EqualTo("userId"));
            Assert.That(token.GetPartitionKeyPropertyNames(), Is.EqualTo(new[] { nameof(LoginToken.UserId) }));
            Assert.That(token.GetDefaultTimeToLive(), Is.EqualTo(14_400));
            Assert.That(claim.GetContainer(), Is.EqualTo("WorkItemClaims"));
            Assert.That(provider.GetContainer(), Is.EqualTo("WorkItemProviders"));
            Assert.That(provider.GetPartitionKeyPropertyNames(), Is.EqualTo(new[] { nameof(WorkItemProvider.Id) }));
            Assert.That(provider.FindProperty(nameof(WorkItemProvider.Id))!.GetJsonPropertyName(), Is.EqualTo("id"));
            Assert.That(provider.GetDiscriminatorPropertyName(), Is.Null);
            Assert.That(claim.GetPartitionKeyPropertyNames(), Is.EqualTo(new[] { nameof(WorkItemClaim.ProviderId) }));
            Assert.That(claim.FindProperty(nameof(WorkItemClaim.ProviderId))!.GetJsonPropertyName(), Is.EqualTo("providerId"));
            Assert.That(token.FindProperty(nameof(LoginToken.TimeToLiveSeconds))!.GetJsonPropertyName(), Is.EqualTo("ttl"));
            Assert.That(user.GetDiscriminatorPropertyName(), Is.Null);
            Assert.That(session.GetDiscriminatorPropertyName(), Is.Null);
            Assert.That(token.GetDiscriminatorPropertyName(), Is.Null);
        });

        var query = context.Users.Where(account => account.Email.ToLower() == "user@example.com").ToQueryString();
        Assert.That(query, Does.Contain("LOWER"));
        Assert.That(query, Does.Contain("Email"));
    }

    [Test]
    public void DeviceLoginServiceAndRepositoryUseScopedLifetimes()
    {
        var services = new ServiceCollection();
        global::Services.Services.AddServices(services, new ConfigurationBuilder().Build(), false);
        Assert.Multiple(() =>
        {
            Assert.That(services.Single(service => service.ServiceType == typeof(DeviceLoginService)).Lifetime, Is.EqualTo(ServiceLifetime.Scoped));
            Assert.That(services.Single(service => service.ServiceType == typeof(IDeviceLoginRepository)).Lifetime, Is.EqualTo(ServiceLifetime.Scoped));
        });
    }

    [Test]
    public void AddServices_CloudIntegrationsDisabled_ResolvesDatabaseBackedServices()
    {
        var services = new ServiceCollection();
        services.AddHttpClient();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Database:AccountEndpoint"] = "https://localhost:8081/",
            ["Database:Key"] = "test-key",
            ["Database:DatabaseName"] = "test"
        }).Build();
        services.AddSingleton<IConfiguration>(configuration);
        global::Services.Services.AddServices(services, configuration, false);

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true
        });
        using var scope = provider.CreateScope();
        Assert.That(scope.ServiceProvider.GetRequiredService<DeviceLoginService>(), Is.Not.Null);
        Assert.That(scope.ServiceProvider.GetRequiredService<WorkItemTriggerService>(), Is.Not.Null);
    }

    [Test]
    public async Task RepositoryFindsUsersCreatesSessionsAndDoesNotExtendTokens()
    {
        var options = new DbContextOptionsBuilder<DatabaseContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var context = new DatabaseContext(options);
        context.Users.Add(new AccountUser
        {
            Id = "user-1",
            Email = "User@Example.com"
        });
        await context.SaveChangesAsync();
        var repository = new EfDeviceLoginRepository(context);

        Assert.That((await repository.FindUserByEmailAsync("user@example.com", default))?.Id, Is.EqualTo("user-1"));
        Assert.That(await repository.FindUserByEmailAsync("missing@example.com", default), Is.Null);

        var session = new DeviceLoginSession
        {
            Id = "session-1",
            UserId = "user-1",
            DeviceSecretHash = "secret",
            TokenHash = "hash",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(10),
            TimeToLiveSeconds = 600
        };
        Assert.That(await repository.CreateSessionAsync(session, default), Is.True);
        var loaded = await repository.FindSessionAsync(session.Id, default);
        Assert.That(loaded?.UserId, Is.EqualTo("user-1"));
        loaded!.ApprovedAt = DateTimeOffset.UtcNow;
        Assert.That(await repository.ApproveSessionAsync(loaded, default), Is.True);
        Assert.That((await repository.FindSessionAsync(session.Id, default))!.ApprovedAt, Is.EqualTo(loaded.ApprovedAt));

        var expiry = DateTimeOffset.UtcNow.AddHours(4);
        var token = new LoginToken
        {
            Id = "token-hash",
            UserId = "user-1",
            ExpiresAt = expiry,
            TimeToLiveSeconds = 14_400
        };
        await repository.EnsureTokenAsync(token, default);
        await repository.EnsureTokenAsync(new LoginToken
        {
            Id = token.Id,
            UserId = token.UserId,
            ExpiresAt = expiry.AddHours(1),
            TimeToLiveSeconds = 14_400
        }, default);
        var stored = await context.Tokens.AsNoTracking().SingleAsync();
        Assert.That(stored.ExpiresAt, Is.EqualTo(expiry));
    }

    [Test]
    public async Task AccountUserRepository_GitHubUsernameOnCreateAndUpdate_PersistsUsername()
    {
        var options = new DbContextOptionsBuilder<DatabaseContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var context = new DatabaseContext(options);
        var repository = new Services.Users.EfAccountUserRepository(context);
        var user = new AccountUser
        {
            Id = "user-1",
            Email = "user@example.com",
            OrganisationId = "org-1",
            GitHubUsername = "octocat"
        };

        Assert.That(await repository.TryCreateAsync(user, default), Is.True);
        Assert.That((await repository.FindAsync(user.Id, default))!.GitHubUsername, Is.EqualTo("octocat"));

        user.GitHubUsername = "octo-user";
        Assert.That(await repository.TryUpdateAsync(user, default), Is.True);
        Assert.That((await repository.FindAsync(user.Id, default))!.GitHubUsername, Is.EqualTo("octo-user"));
    }

    [Test]
    public async Task StaleEtagCannotApproveASession()
    {
        var options = new DbContextOptionsBuilder<DatabaseContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var seed = new DatabaseContext(options);
        seed.DeviceSessions.Add(new DeviceLoginSession
        {
            Id = "session",
            UserId = "user",
            DeviceSecretHash = "secret",
            TokenHash = "token",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(10),
            TimeToLiveSeconds = 600,
            ETag = "v1"
        });
        await seed.SaveChangesAsync();

        await using var staleContext = new DatabaseContext(options);
        var repository = new EfDeviceLoginRepository(staleContext);
        var stale = (await repository.FindSessionAsync("session", default))!;
        await using var otherContext = new DatabaseContext(options);
        var current = await otherContext.DeviceSessions.SingleAsync();
        current.ETag = "v2";
        otherContext.Entry(current).Property(x => x.ETag).IsModified = true;
        await otherContext.SaveChangesAsync();

        stale.ApprovedAt = DateTimeOffset.UtcNow;
        Assert.That(await repository.ApproveSessionAsync(stale, default), Is.False);
        Assert.That((await repository.FindSessionAsync("session", default))!.ApprovedAt, Is.Null);
    }

    [Test]
    public async Task RepositoryRejectsAmbiguousEmailAddresses()
    {
        var options = new DbContextOptionsBuilder<DatabaseContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var context = new DatabaseContext(options);
        context.Users.AddRange(
            new AccountUser
            {
                Id = "one",
                Email = "user@example.com"
            },
            new AccountUser
            {
                Id = "two",
                Email = "USER@example.com"
            });
        await context.SaveChangesAsync();
        var repository = new EfDeviceLoginRepository(context);
        Assert.ThrowsAsync<InvalidOperationException>(async () => await repository.FindUserByEmailAsync("user@example.com", default));
    }
}
