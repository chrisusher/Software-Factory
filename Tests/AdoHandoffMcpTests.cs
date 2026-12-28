using System.Text.Json;
using CLI;
using Shared.WorkItems;
using NUnit.Framework;

namespace Tests;

public class AdoHandoffMcpTests
{
    [Test]
    public async Task ListsOnlyAllowedTargetsAndIgnoresNotifications()
    {
        using var input = new StringReader("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}\n{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}\n");
        using var output = new StringWriter();
        await AdoHandoffMcp.ServeAsync(42, ["implementer"], new AgentHandoffContext(new InvestigationWorkItem("title", "original"), ["planner"]), (_, _, _) => Task.CompletedTask, input, output, default);
        var lines = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.That(lines, Has.Length.EqualTo(1));
        using var response = JsonDocument.Parse(lines[0]);
        var targets = response.RootElement.GetProperty("result").GetProperty("tools")[0].GetProperty("inputSchema").GetProperty("properties").GetProperty("target").GetProperty("enum");
        Assert.That(targets.EnumerateArray().Select(x => x.GetString()), Is.EqualTo(new[] { "implementer" }));
    }

    [TestCase("implementer", true)]
    [TestCase("other", false)]
    public async Task ToolUpdatesOnlyAllowedTargets(string target, bool allowed)
    {
        var request = JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            id = 2,
            method = "tools/call",
            @params = new
            {
                name = "handoff_work_item",
                arguments = new
                {
                    target,
                    instructions = "Implement feature",
                    outOfScope = "No deployment"
                }
            }
        });
        using var input = new StringReader(request + "\n");
        using var output = new StringWriter();
        var updates = new List<(int, AgentHandoff)>();
        await AdoHandoffMcp.ServeAsync(42, ["implementer"], new AgentHandoffContext(new InvestigationWorkItem("title", "original"), ["planner"]), (id, agent, _) =>
        {
            updates.Add((id, agent));

            return Task.CompletedTask;
        }, input, output, default);
        using var response = JsonDocument.Parse(output.ToString());
        var result = response.RootElement.GetProperty("result");
        Assert.Multiple(() =>
        {
            Assert.That(updates.Count, Is.EqualTo(allowed ? 1 : 0));

            if (allowed)
            {
                Assert.That(updates[0].Item1, Is.EqualTo(42));
                Assert.That(updates[0].Item2.Target, Is.EqualTo(target));
                Assert.That(updates[0].Item2.Instructions, Is.EqualTo("Implement feature"));
                Assert.That(updates[0].Item2.OutOfScope, Is.EqualTo("No deployment"));
                Assert.That(updates[0].Item2.Visited, Is.EqualTo(new[] { "planner", target }));
            }
            Assert.That(result.TryGetProperty("isError", out var error) && error.GetBoolean(), Is.EqualTo(!allowed));
        });
    }
}
