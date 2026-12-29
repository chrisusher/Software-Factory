using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CLI;
using Shared.Agents;
using Shared.Enums;
using Shared.WorkItems;
using Microsoft.Extensions.Configuration;
using Moq;
using NUnit.Framework;
using Services.WorkItems;
using AdoTrigger = Services.WorkItems.AzureDevOpsWorkItemProvider;
using CliProvider = CLI.AzureDevOpsWorkItemProvider;

namespace Tests;

public class HandoffPipelineTests
{
    [Test]
    public async Task AgentWritesTicketThenTagEventQueuesSeparateRecipientPipeline()
    {
        var ado = new TicketHandler();
        using var provider = new CliProvider("org", "project", "pat", ado);
        var original = new InvestigationWorkItem("title", "original requirement");
        var agents = new[]
        {
            new AgentDefinition
            {
                Id = "planner",
                Instructions = "Plan the work",
                WorkspaceAccessMode = AgentDefinition.ReadOnly,
                AllowedHandoffTargets = ["implementer"]
            },
            new AgentDefinition
            {
                Id = "implementer",
                Instructions = "Implement the work",
                WorkspaceAccessMode = AgentDefinition.WorkspaceWrite
            }
        };
        var result = await AgentOrchestrator.RunAsync(agents, "planner", original, null,
            (_, _, prompt, _) =>
            {
                Assert.That(prompt, Does.Contain("The pipeline writes handoff state"));

                return Task.FromResult("{\"status\":\"handoff\",\"message\":\"Implement the feature\",\"target\":\"implementer\",\"instructions\":\"Implement the feature\",\"outOfScope\":\"Do not deploy\"}");
            },
            async (pending, token) =>
            {
                await provider.WriteHandoffAsync(42, pending, token);

                return await InvestigateCommand.IsHandoffCommittedAsync(provider, 42, ["planner"], pending.Target, token);
            }, default);
        Assert.That(result.Status, Is.EqualTo(AgentResultStatus.Handoff));
        Assert.That(ado.Operations, Is.EqualTo(new[] { "comment", "read", "tag", "read", "read" }));

        var repository = new Mock<IWorkItemClaimRepository>();
        repository.Setup(x => x.TryClaimAsync(It.IsAny<WorkItemReference>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var queueHandler = new QueueHandler();
        var clients = new Mock<IHttpClientFactory>();
        clients.Setup(x => x.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(queueHandler, false));
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AdoWebhook:Organization"] = "org",
            ["AdoWebhook:ProjectId"] = "p",
            ["AdoWebhook:PipelineId"] = "2",
            ["AdoWebhook:Pat"] = "secret"
        }).Build();
        var trigger = new AdoTrigger(new WorkItemTriggerService(repository.Object), clients.Object, config);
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
                rev = 9,
                fields = new Dictionary<string, object>
                {
                    ["System.Tags"] = new
                    {
                        oldValue = "ai-factory",
                        newValue = ado.Tags
                    }
                }
            }
        }));
        Assert.That(await trigger.HandleAsync(payload.RootElement, default), Is.True);
        using var queue = JsonDocument.Parse(queueHandler.Body!);
        var parameters = queue.RootElement.GetProperty("templateParameters");
        Assert.Multiple(() =>
        {
            Assert.That(parameters.GetProperty("agentId").GetString(), Is.EqualTo("implementer"));
            Assert.That(parameters.GetProperty("handoffRevision").GetString(), Is.EqualTo("9"));
        });
        var restored = await provider.GetHandoffAsync(42, default);
        Assert.Multiple(() =>
        {
            Assert.That(restored!.Original.Description, Is.EqualTo("original requirement"));
            Assert.That(restored.Instructions, Is.EqualTo("Implement the feature"));
            Assert.That(restored.OutOfScope, Is.EqualTo("Do not deploy"));
            Assert.That(restored.Visited, Is.EqualTo(new[] { "planner", "implementer" }));
        });
    }

    private sealed class TicketHandler : HttpMessageHandler
    {
        public List<string> Operations { get; } = [];
        public string Tags { get; private set; } = "ai-factory";
        private string? _comment;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Post)
            {
                Operations.Add("comment");
                using var document = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                _comment = document.RootElement.GetProperty("text").GetString();

                return new HttpResponseMessage(HttpStatusCode.OK);
            }

            if (request.Method == HttpMethod.Get && request.RequestUri!.AbsolutePath.EndsWith("/comments", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new
                    {
                        comments = new[]
                        {
                            new
                            {
                                text = _comment
                            }
                        }
                    })
                };
            }

            if (request.Method == HttpMethod.Get)
            {
                Operations.Add("read");

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new
                    {
                        rev = 8,
                        fields = new Dictionary<string, string>
                        {
                            ["System.Tags"] = Tags,
                            ["System.Title"] = "title",
                            ["System.Description"] = "original requirement"
                        }
                    })
                };
            }
            Operations.Add("tag");
            using var patch = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            Tags = patch.RootElement[1].GetProperty("value").GetString()!;

            return new HttpResponseMessage(HttpStatusCode.OK);
        }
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
}
