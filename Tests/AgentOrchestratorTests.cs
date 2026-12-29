using CLI;
using Shared.WorkItems;
using NUnit.Framework;
using Shared.Agents;
using Shared.Enums;
using System.Text.Json;

namespace Tests;

public class AgentOrchestratorTests
{
    private static AgentDefinition Agent(string id, params string[] targets) => new()
    {
        Id = id,
        Instructions = "Do the work",
        WorkspaceAccessMode = AgentDefinition.ReadOnly,
        AllowedHandoffTargets = targets
    };
    private static readonly InvestigationWorkItem Item = new("Original title", "Original requirement");

    [TestCase(AgentResultStatus.Completed, "completed")]
    [TestCase(AgentResultStatus.Blocked, "blocked")]
    public async Task Run_CompletedOrBlockedAgent_ReturnsMessage(AgentResultStatus status, string wireStatus)
    {
        var result = await AgentOrchestrator.RunAsync([Agent("planner")], "planner", Item, null,
            (_, _, _, _) => Task.FromResult($"{{\"status\":\"{wireStatus}\",\"message\":\"details\",\"target\":null,\"instructions\":null,\"outOfScope\":null}}"),
            (_, _) => Task.FromResult(true), default);
        Assert.That(result, Is.EqualTo(new AgentResult(status, "details", null)));
    }

    [Test]
    public void CreateResponseSchema_RestrictsTargetsToRegisteredAgentIds()
    {
        using var schema = JsonDocument.Parse(AgentOrchestrator.CreateResponseSchema(["planner", "implementer", "implementer"]));
        var target = schema.RootElement.GetProperty("properties").GetProperty("target");
        var choices = target.GetProperty("anyOf").EnumerateArray().ToArray();
        var properties = schema.RootElement.GetProperty("properties");

        Assert.Multiple(() =>
        {
            Assert.That(choices[0].GetProperty("enum").EnumerateArray().Select(value => value.GetString()), Is.EqualTo(new[] { "implementer", "planner" }));
            Assert.That(choices[1].GetProperty("type").GetString(), Is.EqualTo("null"));
            Assert.That(properties.GetProperty("instructions").GetProperty("type").EnumerateArray().Select(value => value.GetString()), Is.EqualTo(new[] { "string", "null" }));
            Assert.That(properties.GetProperty("outOfScope").GetProperty("type").EnumerateArray().Select(value => value.GetString()), Is.EqualTo(new[] { "string", "null" }));
        });
    }

    [Test]
    public void CreateResponseSchema_WithoutRegisteredTargets_AllowsOnlyNullTarget()
    {
        using var schema = JsonDocument.Parse(AgentOrchestrator.CreateResponseSchema([]));
        Assert.That(schema.RootElement.GetProperty("properties").GetProperty("target").GetProperty("type").GetString(), Is.EqualTo("null"));
    }

    [Test]
    public async Task Handoff_SavedContextToRecipient_StartsSeparateRun()
    {
        var agents = new[] { Agent("planner", "reviewer"), Agent("reviewer", "implementer"), Agent("implementer") };
        var calls = new List<string>();
        var first = await AgentOrchestrator.RunAsync(agents, "planner", Item, null, (agent, context, _, _) =>
        {
            calls.Add(agent.Id);
            Assert.That(context.Visited, Is.EqualTo(new[] { "planner" }));

            return Task.FromResult("{\"status\":\"handoff\",\"message\":\"brief\",\"target\":\"reviewer\",\"instructions\":\"Review acceptance criteria\",\"outOfScope\":\"Do not implement\"}");
        }, (_, _) => Task.FromResult(true), default);
        Assert.Multiple(() =>
        {
            Assert.That(first.Status, Is.EqualTo(AgentResultStatus.Handoff));
            Assert.That(calls, Is.EqualTo(new[] { "planner" }));
        });

        var saved = new AgentHandoff("reviewer", "Review acceptance criteria", "Do not implement", Item, ["planner", "reviewer"]);
        var second = await AgentOrchestrator.RunAsync(agents, "reviewer", new InvestigationWorkItem("changed", "changed"), saved,
            (agent, context, prompt, _) =>
            {
                calls.Add(agent.Id);
                Assert.Multiple(() =>
                {
                    Assert.That(context.Visited, Is.EqualTo(new[] { "planner", "reviewer" }));
                    Assert.That(prompt, Does.Contain("Original requirement").And.Contain("Review acceptance criteria").And.Contain("Do not implement")
                        .And.Contain("pipeline runner will run the configured verification command")
                        .And.Contain("Do not try to run the configured verification command"));
                    Assert.That(agent.AllowedHandoffTargets, Is.EqualTo(new[] { "implementer" }));
                });

                return Task.FromResult("{\"status\":\"handoff\",\"message\":\"next\",\"target\":\"implementer\",\"instructions\":\"Implement the change\",\"outOfScope\":\"Do not deploy\"}");
            }, (_, _) => Task.FromResult(true), default, AgentWorkflow.Implementation);
        Assert.That(second.Status, Is.EqualTo(AgentResultStatus.Handoff));
        Assert.That(calls, Is.EqualTo(new[] { "planner", "reviewer" }));
    }

    [Test]
    public async Task Run_InvestigationCompletionPrompt_DescribesWorkItemResultAndTemporaryWorkspace()
    {
        string? capturedPrompt = null;
        var result = await AgentOrchestrator.RunAsync([Agent("planner")], "planner", Item, null,
            (_, _, prompt, _) =>
            {
                capturedPrompt = prompt;

                return Task.FromResult("{\"status\":\"completed\",\"message\":\"Findings\",\"target\":null,\"instructions\":null,\"outOfScope\":null}");
            }, (_, _) => Task.FromResult(true), default);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(AgentResultStatus.Completed));
            Assert.That(capturedPrompt, Does.Contain("runner will save the result on the work item and remove this sandbox"));
            Assert.That(capturedPrompt, Does.Contain("workspace edits are temporary and will not be published"));
            Assert.That(capturedPrompt, Does.Not.Contain("configured verification command"));
            Assert.That(capturedPrompt, Does.Not.Contain("draft Azure DevOps pull request"));
        });
    }

    [TestCase("not json")]
    [TestCase("{\"status\":\"completed\",\"message\":\"done\",\"target\":\"other\",\"instructions\":null,\"outOfScope\":null}")]
    [TestCase("{\"status\":\"handoff\",\"message\":\"\",\"target\":\"other\",\"instructions\":\"brief\",\"outOfScope\":\"None\"}")]
    public void Parse_MalformedAgentResponse_Throws(string response)
    {
        Assert.ThrowsAsync<InvalidOperationException>(async () => await AgentOrchestrator.RunAsync([Agent("planner")], "planner", Item, null,
            (_, _, _, _) => Task.FromResult(response), (_, _) => Task.FromResult(true), default));
    }

    [TestCase("missing", "Unknown agent")]
    [TestCase("other", "cannot hand off")]
    [TestCase("planner", "already visited")]
    public void Handoff_UnknownDisallowedOrRepeatedTarget_Throws(string target, string error)
    {
        var agents = new[] { Agent("planner", "planner"), Agent("other") };
        var exception = Assert.ThrowsAsync<InvalidOperationException>(async () => await AgentOrchestrator.RunAsync(agents, "planner", Item, null,
            (_, _, _, _) => Task.FromResult($"{{\"status\":\"handoff\",\"message\":\"brief\",\"target\":\"{target}\",\"instructions\":\"Implement the change\",\"outOfScope\":\"None\"}}"), (_, _) => Task.FromResult(true), default));
        Assert.That(exception!.Message, Does.Contain(error));
    }

    [Test]
    public void Handoff_MissingSavedStateOrTag_Throws()
    {
        var exception = Assert.ThrowsAsync<InvalidOperationException>(async () => await AgentOrchestrator.RunAsync(
            [Agent("planner", "implementer"), Agent("implementer")], "planner", Item, null,
            (_, _, _, _) => Task.FromResult("{\"status\":\"handoff\",\"message\":\"brief\",\"target\":\"implementer\",\"instructions\":\"Implement the change\",\"outOfScope\":\"None\"}"),
            (_, _) => Task.FromResult(false), default));
        Assert.That(exception!.Message, Does.Contain("did not write the handoff"));
    }

    [Test]
    public void Handoff_FifthTransfer_RejectsAndOmitsTargets()
    {
        var agents = Enumerable.Range(0, 6).Select(i => Agent($"a{i}", $"a{i + 1}")).ToArray();
        var saved = new AgentHandoff("a4", "brief", "none", Item, ["a0", "a1", "a2", "a3", "a4"]);
        var exception = Assert.ThrowsAsync<InvalidOperationException>(async () => await AgentOrchestrator.RunAsync(agents, "a4", Item, saved,
            (agent, _, _, _) =>
            {
                Assert.That(agent.AllowedHandoffTargets, Is.Empty);

                return Task.FromResult("{\"status\":\"handoff\",\"message\":\"brief\",\"target\":\"a5\",\"instructions\":\"Implement the change\",\"outOfScope\":\"None\"}");
            }, (_, _) => Task.FromResult(true), default));
        Assert.That(exception!.Message, Does.Contain("four-handoff"));
    }

    [Test]
    public void Run_RepeatedAgentInSavedState_Throws()
    {
        var saved = new AgentHandoff("planner", "brief", "none", Item, ["planner", "reviewer", "planner"]);
        Assert.ThrowsAsync<InvalidOperationException>(async () => await AgentOrchestrator.RunAsync([Agent("planner")], "planner", Item, saved,
            (_, _, _, _) => throw new AssertionException("Must not start a session"), (_, _) => Task.FromResult(true), default));
    }
}
