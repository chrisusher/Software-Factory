using CLI;
using NUnit.Framework;
using Shared.Agents;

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

    [Test]
    public async Task DirectCompletionAndBlockerReturnTheirMessages()
    {
        foreach (var status in new[] { "completed", "blocked" })
        {
            var result = await AgentOrchestrator.RunAsync([Agent("planner")], "planner", Item,
                (_, _, _) => Task.FromResult($"{{\"status\":\"{status}\",\"message\":\"details\",\"target\":null}}"), (_, _) => Task.FromResult(true), default);
            Assert.That(result, Is.EqualTo(new AgentResult(status, "details", null)));
        }
    }

    [Test]
    public async Task HandoffsStartFreshSessionsWithOriginalItemAndLatestBrief()
    {
        var agents = new[] { Agent("planner", "reviewer"), Agent("reviewer", "implementer"), Agent("implementer") };
        var calls = new List<(string Id, string Prompt)>();
        var replies = new Queue<string>(["{\"status\":\"handoff\",\"message\":\"first brief\",\"target\":\"reviewer\"}",
            "{\"status\":\"handoff\",\"message\":\"second brief\",\"target\":\"implementer\"}",
            "{\"status\":\"completed\",\"message\":\"done\",\"target\":null}"]);
        var result = await AgentOrchestrator.RunAsync(agents, "planner", Item, (agent, prompt, _) =>
        {
            calls.Add((agent.Id, prompt));
            return Task.FromResult(replies.Dequeue());
        }, (_, _) => Task.FromResult(true), default);
        Assert.Multiple(() =>
        {
            Assert.That(result.Message, Is.EqualTo("done"));
            Assert.That(calls.Select(c => c.Id), Is.EqualTo(new[] { "planner", "reviewer", "implementer" }));
            Assert.That(calls[1].Prompt, Does.Contain("Original requirement").And.Contain("first brief"));
            Assert.That(calls[2].Prompt, Does.Contain("Original requirement").And.Contain("second brief"));
        });
    }

    [TestCase("not json")]
    [TestCase("{\"status\":\"completed\",\"message\":\"done\",\"target\":\"other\"}")]
    [TestCase("{\"status\":\"handoff\",\"message\":\"\",\"target\":\"other\"}")]
    [TestCase("{\"status\":\"unknown\",\"message\":\"done\",\"target\":null}")]
    public void MalformedResponsesAreRejected(string response)
    {
        Assert.ThrowsAsync<InvalidOperationException>(async () => await AgentOrchestrator.RunAsync([Agent("planner")], "planner", Item,
            (_, _, _) => Task.FromResult(response), (_, _) => Task.FromResult(true), default));
    }

    [TestCase("missing", "Unknown agent")]
    [TestCase("other", "cannot hand off")]
    [TestCase("planner", "already visited")]
    public void InvalidTargetsAndLoopsAreRejected(string target, string error)
    {
        var agents = new[] { Agent("planner", "planner"), Agent("other") };
        var exception = Assert.ThrowsAsync<InvalidOperationException>(async () => await AgentOrchestrator.RunAsync(agents, "planner", Item,
            (_, _, _) => Task.FromResult($"{{\"status\":\"handoff\",\"message\":\"brief\",\"target\":\"{target}\"}}"), (_, _) => Task.FromResult(true), default));
        Assert.That(exception!.Message, Does.Contain(error));
    }

    [Test]
    public void HandoffRequiresAgentToUpdateWorkItemTag()
    {
        var calls = 0;
        var exception = Assert.ThrowsAsync<InvalidOperationException>(async () => await AgentOrchestrator.RunAsync(
            [Agent("planner", "implementer"), Agent("implementer")], "planner", Item,
            (_, _, _) => { calls++; return Task.FromResult("{\"status\":\"handoff\",\"message\":\"brief\",\"target\":\"implementer\"}"); },
            (_, _) => Task.FromResult(false), default));
        Assert.That(exception!.Message, Does.Contain("did not update the work item tag"));
        Assert.That(calls, Is.EqualTo(1));
    }

    [Test]
    public async Task ToolTargetsExcludeVisitedAndUnknownAgents()
    {
        var snapshots = new List<string[]>();
        var agents = new[] { Agent("planner", "reviewer", "missing"), Agent("reviewer", "planner", "implementer"), Agent("implementer") };
        var replies = new Queue<string>(["{\"status\":\"handoff\",\"message\":\"brief\",\"target\":\"reviewer\"}",
            "{\"status\":\"handoff\",\"message\":\"brief\",\"target\":\"implementer\"}",
            "{\"status\":\"completed\",\"message\":\"done\",\"target\":null}"]);
        await AgentOrchestrator.RunAsync(agents, "planner", Item, (agent, _, _) =>
        {
            snapshots.Add(agent.AllowedHandoffTargets);
            return Task.FromResult(replies.Dequeue());
        }, (_, _) => Task.FromResult(true), default);
        Assert.That(snapshots, Is.EqualTo(new[] { new[] { "reviewer" }, new[] { "implementer" }, Array.Empty<string>() }));
    }

    [Test]
    public void FifthHandoffIsRejected()
    {
        var agents = Enumerable.Range(0, 6).Select(i => Agent($"a{i}", $"a{i + 1}")).ToArray();
        var calls = 0;
        var exposedTargets = new List<string[]>();
        var exception = Assert.ThrowsAsync<InvalidOperationException>(async () => await AgentOrchestrator.RunAsync(agents, "a0", Item,
            (agent, _, _) =>
            {
                exposedTargets.Add(agent.AllowedHandoffTargets);
                return Task.FromResult($"{{\"status\":\"handoff\",\"message\":\"brief\",\"target\":\"a{++calls}\"}}");
            }, (_, _) => Task.FromResult(true), default));
        Assert.That(exception!.Message, Does.Contain("four-handoff"));
        Assert.That(calls, Is.EqualTo(5));
        Assert.That(exposedTargets[4], Is.Empty);
    }
}
