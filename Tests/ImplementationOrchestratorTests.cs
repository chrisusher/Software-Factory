using CLI;
using NUnit.Framework;
using Shared.Agents;
using Shared.Enums;
using Shared.WorkItems;

namespace Tests;

public class ImplementationOrchestratorTests
{
    private static AgentDefinition Agent(string id, params string[] targets) => new()
    {
        Id = id,
        Instructions = "Perform your task",
        WorkspaceAccessMode = AgentDefinition.ReadOnly,
        AllowedHandoffTargets = targets
    };

    [Test]
    public async Task Handoff_OriginalItemAndBrief_StartsFreshRecipientSession()
    {
        var calls = new List<string>();
        var result = await ImplementationOrchestrator.RunAsync([Agent("planner", "implementer"), Agent("implementer")], "planner",
            new InvestigationWorkItem("title", "original requirement"), (agent, prompt, _) =>
            {
                calls.Add(agent.Id);
                Assert.That(prompt, Does.Contain("original requirement").And.Contain("verification checks you ran"));

                if (agent.Id == "planner")
                {
                    Assert.That(prompt, Does.Contain("Allowed handoff target IDs are exactly this JSON array: [\"implementer\"]")
                        .And.Contain("Never use a work item ID"));

                    return Task.FromResult("{\"status\":\"handoff\",\"message\":\"acceptance brief\",\"target\":\"implementer\"}");
                }
                Assert.That(prompt, Does.Contain("acceptance brief"));

                return Task.FromResult("{\"status\":\"completed\",\"message\":\"done\",\"target\":null}");
            }, default);
        Assert.That(result.Status, Is.EqualTo(AgentResultStatus.Completed));
        Assert.That(calls, Is.EqualTo(new[] { "planner", "implementer" }));
    }

    [Test]
    public async Task SavedWorkItemHandoffStartsTheRecipientWithInstructionsAndScope()
    {
        var original = new InvestigationWorkItem("title", "original requirement");
        var handoff = new AgentHandoff("implementer", "Implement the requested change", "Do not deploy", original, ["planner", "implementer"]);
        var calls = new List<string>();

        var result = await ImplementationOrchestrator.RunAsync([Agent("planner", "implementer"), Agent("implementer")], "implementer", original,
            (agent, prompt, _) =>
            {
                calls.Add(agent.Id);
                Assert.That(prompt, Does.Contain("Implement the requested change").And.Contain("Do not deploy"));

                return Task.FromResult("{\"status\":\"completed\",\"message\":\"done\",\"target\":null}");
            }, default, handoff);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(AgentResultStatus.Completed));
            Assert.That(calls, Is.EqualTo(new[] { "implementer" }));
        });
    }

    [TestCase("missing", "unknown handoff target")]
    [TestCase("other", "cannot hand off")]
    [TestCase("planner", "already visited")]
    public void Handoff_UnknownOrDisallowedTarget_Throws(string target, string error)
    {
        var exception = Assert.ThrowsAsync<InvalidOperationException>(async () => await ImplementationOrchestrator.RunAsync(
            [Agent("planner", "planner"), Agent("other")], "planner", new InvestigationWorkItem("title", "requirement"),
            (_, _, _) => Task.FromResult($"{{\"status\":\"handoff\",\"message\":\"brief\",\"target\":\"{target}\"}}"), default));
        Assert.That(exception!.Message, Does.Contain(error));
    }
}
