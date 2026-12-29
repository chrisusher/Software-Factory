using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CLI;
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
        var context = new AgentHandoffContext(new InvestigationWorkItem("title", "original requirement"), ["planner"]);
        var request = JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            id = 1,
            method = "tools/call",
            @params = new
            {
                name = "handoff_work_item",
                arguments = new
                {
                    target = "implementer",
                    instructions = "Implement the feature",
                    outOfScope = "Do not deploy"
                }
            }
        });
        using var input = new StringReader(request + "\n");
        using var output = new StringWriter();
        await AdoHandoffMcp.ServeAsync(42, ["implementer"], context, provider.WriteHandoffAsync, input, output, default);
        using var toolResult = JsonDocument.Parse(output.ToString());
        Assert.That(toolResult.RootElement.GetProperty("result").TryGetProperty("isError", out _), Is.False);
        Assert.That(ado.Operations, Is.EqualTo(new[] { "comment", "read", "tag" }));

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
                            ["System.Tags"] = Tags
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
