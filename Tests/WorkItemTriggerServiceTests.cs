using System.Text.Json;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moq;
using NUnit.Framework;
using Services.Database;
using Services.WorkItems;

namespace Tests;

[TestFixture]
public class WorkItemTriggerServiceTests
{
    [Test]
    public async Task ClaimStoresNormalizedProviderId()
    {
        var options = new DbContextOptionsBuilder<DatabaseContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var context = new DatabaseContext(options);
        var repository = new EfWorkItemClaimRepository(context);

        Assert.That(await repository.TryClaimAsync(new WorkItemReference("Azure-DevOps", "org", "project", "1"), default), Is.True);
        Assert.That((await context.WorkItemClaims.SingleAsync()).ProviderId, Is.EqualTo("azure-devops"));
    }

    [TestCase("", "ai-factory", true)]
    [TestCase("other", "other; AI-FACTORY", true)]
    [TestCase("ai-factory", "ai-factory; other", false)]
    [TestCase("ai-factory", "other", false)]
    [TestCase("", "ai-factory-other", false)]
    public void DetectsOnlyNewExactTag(string oldTags, string newTags, bool expected)
    {
        using var payload = JsonDocument.Parse(JsonSerializer.Serialize(new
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
                workItemId = 42,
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
        Assert.That(AzureDevOpsWorkItemProvider.TryGetAddedTag(payload.RootElement, "project", "ai-factory", out _), Is.EqualTo(expected));
        Assert.That(AzureDevOpsWorkItemProvider.TryGetAddedTag(payload.RootElement, "another", "ai-factory", out _), Is.False);
    }

    [Test]
    public void MissingOldValueMeansNoPriorTags()
    {
        using var payload = JsonDocument.Parse("""{"eventType":"workitem.updated","resourceContainers":{"project":{"id":"p"}},"resource":{"workItemId":1,"fields":{"System.Tags":{"newValue":"ai-factory"}}}}""");
        Assert.That(AzureDevOpsWorkItemProvider.TryGetAddedTag(payload.RootElement, "p", "ai-factory", out var item), Is.True);
        Assert.That(item, Is.EqualTo(1));
    }

    [TestCase("ai-factory; ai-factory:planner", "ai-factory; ai-factory:implementer", true)]
    [TestCase("ai-factory; ai-factory:implementer", "ai-factory; ai-factory:implementer; other", false)]
    [TestCase("ai-factory", "ai-factory; ai-factory:planner; ai-factory:implementer", false)]
    [TestCase("", "ai-factory:implementer", false)]
    public void AgentTagChangeTriggersOneHandoff(string oldTags, string newTags, bool expected)
    {
        using var payload = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            eventType = "workitem.updated",
            resourceContainers = new
            {
                project = new
                {
                    id = "p"
                }
            },
            resource = new
            {
                workItemId = 42,
                rev = 17,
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
        var actual = AzureDevOpsWorkItemProvider.TryGetTrigger(payload.RootElement, "p", "ai-factory", out _, out var agent, out var revision);
        Assert.That(actual, Is.EqualTo(expected));

        if (expected)
        {
            Assert.That(agent, Is.EqualTo("implementer"));
            Assert.That(revision, Is.EqualTo(17));
        }
    }

    [Test]
    public async Task HandoffEventUsesRevisionScopedClaimAndQueuesRecipient()
    {
        var expected = new WorkItemReference("azure-devops", "org", "p", "1", "handoff:12", "implementer");
        var repository = new Mock<IWorkItemClaimRepository>();
        repository.Setup(x => x.TryClaimAsync(expected, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var clients = new Mock<IHttpClientFactory>(MockBehavior.Strict);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AdoWebhook:Organization"] = "org",
            ["AdoWebhook:ProjectId"] = "p",
            ["AdoWebhook:PipelineId"] = "2",
            ["AdoWebhook:Pat"] = "secret"
        }).Build();
        var service = new AzureDevOpsWorkItemProvider(new WorkItemTriggerService(repository.Object), clients.Object, config);
        using var payload = JsonDocument.Parse("""{"eventType":"workitem.updated","resourceContainers":{"project":{"id":"p"}},"resource":{"workItemId":1,"rev":12,"fields":{"System.Tags":{"oldValue":"ai-factory","newValue":"ai-factory; ai-factory:implementer"}}}}""");
        Assert.That(await service.HandleAsync(payload.RootElement, default), Is.False);
        repository.Verify(x => x.TryClaimAsync(expected, It.IsAny<CancellationToken>()), Times.Once);
        clients.VerifyNoOtherCalls();
    }

    [Test]
    public async Task DuplicateClaimDoesNotQueuePipeline()
    {
        var repository = new Mock<IWorkItemClaimRepository>();
        repository.Setup(x => x.TryClaimAsync(new WorkItemReference("azure-devops", "org", "p", "1"), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var clients = new Mock<IHttpClientFactory>(MockBehavior.Strict);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AdoWebhook:Organization"] = "org",
            ["AdoWebhook:ProjectId"] = "p",
            ["AdoWebhook:PipelineId"] = "2",
            ["AdoWebhook:Pat"] = "secret"
        }).Build();
        var service = new AzureDevOpsWorkItemProvider(new WorkItemTriggerService(repository.Object), clients.Object, config);
        using var payload = JsonDocument.Parse("""{"eventType":"workitem.updated","resourceContainers":{"project":{"id":"p"}},"resource":{"workItemId":1,"fields":{"System.Tags":{"newValue":"ai-factory"}}}}""");
        Assert.That(await service.HandleAsync(payload.RootElement, CancellationToken.None), Is.False);
        clients.VerifyNoOtherCalls();
    }

    [Test]
    public async Task QueuePassesAgentAndHandoffRevisionToNewPipeline()
    {
        var handler = new QueueHandler();
        var clients = new Mock<IHttpClientFactory>();
        clients.Setup(x => x.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(handler, false));
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AdoWebhook:PipelineId"] = "2",
            ["AdoWebhook:Pat"] = "secret"
        }).Build();
        var service = new AzureDevOpsWorkItemProvider(new WorkItemTriggerService(Mock.Of<IWorkItemClaimRepository>()), clients.Object, config);
        await service.QueueAsync(new WorkItemReference("azure-devops", "org", "p", "42", "handoff:17", "implementer"), default);
        using var document = JsonDocument.Parse(handler.Body!);
        var parameters = document.RootElement.GetProperty("templateParameters");
        Assert.Multiple(() =>
        {
            Assert.That(parameters.GetProperty("workItemId").GetString(), Is.EqualTo("42"));
            Assert.That(parameters.GetProperty("agentId").GetString(), Is.EqualTo("implementer"));
            Assert.That(parameters.GetProperty("handoffRevision").GetString(), Is.EqualTo("17"));
        });
    }

    private sealed class QueueHandler : HttpMessageHandler
    {
        public string? Body
        {
            get; private set;
        }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);

            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    [Test]
    public void QueueFailureDoesNotReleaseClaim()
    {
        var item = new WorkItemReference("provider", "org", "project", "123");
        var repository = new Mock<IWorkItemClaimRepository>(MockBehavior.Strict);
        repository.Setup(x => x.TryClaimAsync(item, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var provider = new Mock<IInvestigationQueue>();
        provider.Setup(x => x.QueueAsync(item, It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("queue failed"));
        var workflow = new WorkItemTriggerService(repository.Object);
        Assert.ThrowsAsync<HttpRequestException>(async () => await workflow.HandleAsync(item, provider.Object, CancellationToken.None));
        repository.Verify(x => x.TryClaimAsync(item, It.IsAny<CancellationToken>()), Times.Once);
        repository.VerifyNoOtherCalls();
    }
}
