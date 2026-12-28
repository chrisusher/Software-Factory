using CLI;
using NUnit.Framework;
using Shared.Agents;

namespace Tests;

public class InvestigateCommandTests
{
    [Test]
    public void CodexExecUsesTerraWithHighReasoning()
    {
        var args = InvestigateCommand.CodexExecArguments("sandbox-123", new AgentDefinition { WorkspaceAccessMode = "read-only", AllowedHandoffTargets = ["implementer"] }, "org", "project", 42);
        Assert.That(args, Does.Contain("read-only"));
        Assert.That(args, Does.Contain("mcp_servers.ado_handoff.command=\"python3\""));
        Assert.That(args, Does.Contain("/tmp/aifactory-response-schema.json"));
        Assert.That(args, Does.Contain("gpt-6.1-terra"));
    }

    [Test]
    public void CodexExecOmitsHandoffToolWhenNoTargetsRemain()
    {
        var args = InvestigateCommand.CodexExecArguments("sandbox-123", new AgentDefinition { WorkspaceAccessMode = "workspace-write" }, "org", "project", 42);
        Assert.That(args, Does.Contain("workspace-write"));
        Assert.That(args, Has.None.Contains("mcp_servers.ado_handoff"));
    }

    [Test]
    public async Task StreamsOutputBeforeProcessExitsAndCapturesResult()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Ignore("This process test requires /bin/sh.");
        }

        using var stdout = new SignalingWriter();
        using var stderr = new StringWriter();
        var process = InvestigateCommand.RunProcessAsync("/bin/sh", ["-c", "printf 'first'; sleep 2; printf 'second'; printf 'diagnostic' >&2"], null, stdout, stderr, CancellationToken.None);

        await stdout.FirstWrite.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.That(process.IsCompleted, Is.False, "Output should be visible while the process is still running.");

        var result = await process;
        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo("firstsecond"));
            Assert.That(stdout.ToString(), Is.EqualTo("firstsecond"));
            Assert.That(stderr.ToString(), Is.EqualTo("diagnostic"));
        });
    }

    [Test]
    public void NonzeroExitShowsOutputAndReportsFailure()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Ignore("This process test requires /bin/sh.");
        }

        using var stderr = new StringWriter();
        var error = Assert.ThrowsAsync<InvalidOperationException>(async () => await InvestigateCommand.RunProcessAsync(
            "/bin/sh", ["-c", "printf 'failed diagnostic' >&2; exit 9"], null, null, stderr, CancellationToken.None));

        Assert.Multiple(() =>
        {
            Assert.That(stderr.ToString(), Is.EqualTo("failed diagnostic"));
            Assert.That(error!.Message, Does.Contain("exit code 9"));
        });
    }

    [Test]
    public async Task AgentSessionCapturesStructuredOutputAndStreamsDiagnostics()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Ignore("This process test requires /bin/sh.");
        }

        using var stderr = new StringWriter();
        var result = await InvestigateCommand.RunAgentProcessAsync("/bin/sh",
            ["-c", "cat >/dev/null; printf '{\"status\":\"completed\"}'; printf 'session diagnostic' >&2"], "prompt", stderr, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo("{\"status\":\"completed\"}"));
            Assert.That(stderr.ToString(), Is.EqualTo("session diagnostic"));
        });
    }

    [Test]
    public void FailedAgentSessionStreamsDiagnosticsBeforeReportingFailure()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Ignore("This process test requires /bin/sh.");
        }

        using var stderr = new StringWriter();
        var error = Assert.ThrowsAsync<InvalidOperationException>(async () => await InvestigateCommand.RunAgentProcessAsync(
            "/bin/sh", ["-c", "printf 'model access denied' >&2; exit 9"], new string('x', 1024 * 1024), stderr, CancellationToken.None));

        Assert.Multiple(() =>
        {
            Assert.That(stderr.ToString(), Is.EqualTo("model access denied"));
            Assert.That(error!.Message, Does.Contain("exit code 9"));
        });
    }

    private sealed class SignalingWriter : StringWriter
    {
        public TaskCompletionSource FirstWrite { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async Task WriteAsync(ReadOnlyMemory<char> buffer, CancellationToken cancellationToken = default)
        {
            await base.WriteAsync(buffer, cancellationToken);
            FirstWrite.TrySetResult();
        }
    }
}
