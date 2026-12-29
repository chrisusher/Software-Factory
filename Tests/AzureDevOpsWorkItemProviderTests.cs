using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CLI;
using NUnit.Framework;
using Shared.Enums;
using Shared.WorkItems;

namespace Tests;

public class AzureDevOpsWorkItemProviderTests
{
    [TestCase("ai-factory; other; ai-factory-running", "replace", "ai-factory; other; ai-factory-completed")]
    [TestCase(null, "add", "ai-factory-completed")]
    public async Task SetStatusReplacesExistingStatusTags(string? originalTags, string expectedOperation, string expectedTags)
    {
        var handler = new WorkItemHandler(originalTags);
        using var provider = new AzureDevOpsWorkItemProvider("org", "project", "pat", handler);

        await provider.SetStatusAsync(42, InvestigationStatus.Completed, CancellationToken.None);

        using var patch = JsonDocument.Parse(handler.PatchBody!);
        Assert.Multiple(() =>
        {
            Assert.That(patch.RootElement[0].GetProperty("value").GetInt32(), Is.EqualTo(7));
            Assert.That(patch.RootElement[1].GetProperty("op").GetString(), Is.EqualTo(expectedOperation));
            Assert.That(patch.RootElement[1].GetProperty("value").GetString(), Is.EqualTo(expectedTags));
        });
    }

    [TestCase("ai-factory; other; ai-factory:planner", "replace", "ai-factory; other; ai-factory:implementer")]
    [TestCase(null, "add", "ai-factory:implementer")]
    public async Task SetAgentTagPreservesOtherTagsAndUsesRevision(string? originalTags, string expectedOperation, string expectedTags)
    {
        var handler = new WorkItemHandler(originalTags);
        using var provider = new AzureDevOpsWorkItemProvider("org", "project", "pat", handler);
        await provider.SetAgentTagAsync(42, "implementer", CancellationToken.None);
        using var patch = JsonDocument.Parse(handler.PatchBody!);
        Assert.Multiple(() =>
        {
            Assert.That(patch.RootElement[0].GetProperty("value").GetInt32(), Is.EqualTo(7));
            Assert.That(patch.RootElement[1].GetProperty("op").GetString(), Is.EqualTo(expectedOperation));
            Assert.That(patch.RootElement[1].GetProperty("value").GetString(), Is.EqualTo(expectedTags));
        });
    }

    [TestCase("other; ai-factory:implementer", "implementer", true)]
    [TestCase("ai-factory:planner; ai-factory:implementer", "implementer", false)]
    [TestCase("ai-factory:planner", "implementer", false)]
    [TestCase(null, "implementer", false)]
    public async Task HandoffRequiresExactlyOneMatchingAgentTag(string? tags, string agent, bool expected)
    {
        using var provider = new AzureDevOpsWorkItemProvider("org", "project", "pat", new WorkItemHandler(tags));
        Assert.That(await provider.HasAgentTagAsync(42, agent, CancellationToken.None), Is.EqualTo(expected));
    }

    [Test]
    public async Task HandoffWritesInstructionsAndScopeBeforeChangingAgentTag()
    {
        var handler = new HandoffHandler();
        using var provider = new AzureDevOpsWorkItemProvider("org", "project", "pat", handler);
        var state = new AgentHandoff("implementer", "Implement the feature", "No deployment", new InvestigationWorkItem("title", "description"), ["planner", "implementer"]);
        await provider.WriteHandoffAsync(42, state, default);
        Assert.That(handler.Methods, Is.EqualTo(new[] { HttpMethod.Post, HttpMethod.Get, HttpMethod.Patch }));
        using var comment = JsonDocument.Parse(handler.Comment!);
        var text = comment.RootElement.GetProperty("text").GetString()!;
        Assert.That(text, Does.Contain("Implement the feature").And.Contain("No deployment"));
        Assert.That(text, Does.Not.Contain("AI_FACTORY_HANDOFF_STATE"));
        var parsed = AgentHandoffTicket.Parse(text, state.Original)!;
        Assert.Multiple(() =>
        {
            Assert.That(parsed.Target, Is.EqualTo("implementer"));
            Assert.That(parsed.Instructions, Is.EqualTo("Implement the feature"));
            Assert.That(parsed.OutOfScope, Is.EqualTo("No deployment"));
            Assert.That(parsed.Visited, Is.EqualTo(new[] { "planner", "implementer" }));
        });
    }

    [Test]
    public void HandoffComment_UsesReadableStateWithoutInternalMarker()
    {
        var state = new AgentHandoff("implementer", "Implement <feature>", "No deployment", new InvestigationWorkItem("title", "description"), ["planner", "implementer"]);

        var text = AgentHandoffTicket.Format(state);
        var parsed = AgentHandoffTicket.Parse(text, state.Original);

        Assert.Multiple(() =>
        {
            Assert.That(text, Does.StartWith("AI Factory handoff to implementer\n\nInstructions:\nImplement <feature>"));
            Assert.That(text, Does.Contain("Agent path: planner -> implementer"));
            Assert.That(text, Does.Not.Contain("AI_FACTORY_HANDOFF_STATE"));
            Assert.That(parsed!.Target, Is.EqualTo(state.Target));
            Assert.That(parsed.Instructions, Is.EqualTo(state.Instructions));
            Assert.That(parsed.OutOfScope, Is.EqualTo(state.OutOfScope));
            Assert.That(parsed.Visited, Is.EqualTo(state.Visited));
        });
    }

    [Test]
    public void Parse_LegacyEncodedHandoffComment_RestoresState()
    {
        var state = new AgentHandoff("implementer", "Implement it", "Do not deploy", new InvestigationWorkItem("title", "description"), ["planner", "implementer"]);
        var encoded = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(state));

        var parsed = AgentHandoffTicket.Parse($"AI Factory handoff to implementer<br><br>AI_FACTORY_HANDOFF_STATE:{encoded}");

        Assert.Multiple(() =>
        {
            Assert.That(parsed!.Target, Is.EqualTo(state.Target));
            Assert.That(parsed.Instructions, Is.EqualTo(state.Instructions));
            Assert.That(parsed.OutOfScope, Is.EqualTo(state.OutOfScope));
            Assert.That(parsed.Visited, Is.EqualTo(state.Visited));
        });
    }

    [Test]
    public async Task ReadsSavedHandoffAcrossCommentPages()
    {
        var state = new AgentHandoff("implementer", "Build it", "Do not deploy", new InvestigationWorkItem("title", "description"), ["planner", "implementer"]);
        var handler = new CommentPagesHandler(AgentHandoffTicket.Format(state));
        using var provider = new AzureDevOpsWorkItemProvider("org", "project", "pat", handler);
        var restored = await provider.GetHandoffAsync(42, default);
        Assert.Multiple(() =>
        {
            Assert.That(handler.Requests, Is.EqualTo(2));
            Assert.That(restored!.Instructions, Is.EqualTo("Build it"));
            Assert.That(restored.OutOfScope, Is.EqualTo("Do not deploy"));
            Assert.That(restored.Original.Description, Is.EqualTo("description"));
        });
    }

    [Test]
    public async Task ReadsCommittedHandoffWhenNewerCommentIsPendingForAnotherAgent()
    {
        var committed = new AgentHandoff("implementer", "Implement", "No deployment", new InvestigationWorkItem("title", "description"), ["planner", "implementer"]);
        var pending = new AgentHandoff("reviewer", "Review", "No code changes", committed.Original, ["planner", "implementer", "reviewer"]);
        var handler = new PendingHandoffHandler(AgentHandoffTicket.Format(pending), AgentHandoffTicket.Format(committed));
        using var provider = new AzureDevOpsWorkItemProvider("org", "project", "pat", handler);

        var restored = await provider.GetHandoffAsync(42, default);

        Assert.Multiple(() =>
        {
            Assert.That(restored!.Target, Is.EqualTo(committed.Target));
            Assert.That(restored.Instructions, Is.EqualTo(committed.Instructions));
            Assert.That(restored.OutOfScope, Is.EqualTo(committed.OutOfScope));
            Assert.That(restored.Visited, Is.EqualTo(committed.Visited));
        });
    }

    private sealed class PendingHandoffHandler(string pending, string committed) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.RequestUri!.AbsolutePath.EndsWith("/comments", StringComparison.Ordinal)
                ? JsonContent.Create(new
                {
                    comments = new[]
                    {
                        new
                        {
                            text = pending
                        },
                        new
                        {
                            text = committed
                        }
                    },
                    continuationToken = (string?)null
                })
                : JsonContent.Create(new
                {
                    rev = 5,
                    fields = new Dictionary<string, object>
                    {
                        ["System.Tags"] = "triage; ai-factory:implementer",
                        ["System.Title"] = "title",
                        ["System.Description"] = "description"
                    }
                });

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = body
            });
        }
    }

    private sealed class CommentPagesHandler(string saved) : HttpMessageHandler
    {
        public int Requests
        {
            get; private set;
        }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (!request.RequestUri!.AbsolutePath.EndsWith("/comments", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new
                    {
                        rev = 5,
                        fields = new Dictionary<string, object>
                        {
                            ["System.Tags"] = "ai-factory:implementer",
                            ["System.Title"] = "title",
                            ["System.Description"] = "description"
                        }
                    })
                });
            }

            Requests++;
            var body = Requests == 1
                ? JsonContent.Create(new
                {
                    comments = new[]
                    {
                        new
                        {
                            text = "unrelated"
                        }
                    },
                    continuationToken = "next"
                })
                : JsonContent.Create(new
                {
                    comments = new[]
                    {
                        new
                        {
                            text = System.Text.Encodings.Web.HtmlEncoder.Default.Encode(saved)
                        }
                    },
                    continuationToken = (string?)null
                });

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = body
            });
        }
    }

    [Test]
    public void FailedStateWriteDoesNotChangeTag()
    {
        var handler = new HandoffHandler
        {
            FailComment = true
        };
        using var provider = new AzureDevOpsWorkItemProvider("org", "project", "pat", handler);
        var state = new AgentHandoff("implementer", "instructions", "none", new InvestigationWorkItem("title", "description"), ["planner", "implementer"]);
        Assert.ThrowsAsync<HttpRequestException>(async () => await provider.WriteHandoffAsync(42, state, default));
        Assert.That(handler.Methods, Is.EqualTo(new[] { HttpMethod.Post }));
    }

    private sealed class HandoffHandler : HttpMessageHandler
    {
        public List<HttpMethod> Methods { get; } = [];
        public bool FailComment
        {
            get; init;
        }
        public string? Comment
        {
            get; private set;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Methods.Add(request.Method);

            if (request.Method == HttpMethod.Post)
            {
                Comment = await request.Content!.ReadAsStringAsync(cancellationToken);

                return new HttpResponseMessage(FailComment ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK);
            }

            if (request.Method == HttpMethod.Get)
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new
                    {
                        rev = 7,
                        fields = new Dictionary<string, string>
                        {
                            ["System.Tags"] = "ai-factory"
                        }
                    })
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class WorkItemHandler(string? tags) : HttpMessageHandler
    {
        public string? PatchBody
        {
            get; private set;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Get)
            {
                var fields = new Dictionary<string, string?>();

                if (tags is not null)
                {
                    fields["System.Tags"] = tags;
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new
                    {
                        rev = 7,
                        fields
                    })
                };
            }

            PatchBody = await request.Content!.ReadAsStringAsync(cancellationToken);

            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}
