using CLI;
using NUnit.Framework;
using Shared.Agents;
using Shared.Interfaces;
using Shared.WorkItems;

namespace Tests;

public class InvestigateCommandTests
{
    [Test]
    public void CodexExecUsesTerraWithHighReasoning()
    {
        var args = InvestigateCommand.CodexExecArguments("sandbox-123", new AgentDefinition
        {
            WorkspaceAccessMode = "read-only",
            AllowedHandoffTargets = ["implementer"]
        }, "org", "project", 42);
        Assert.That(args, Does.Contain("read-only"));
        Assert.That(args, Does.Contain("mcp_servers.ado_handoff.command=\"/tmp/aifactory-handoff\""));
        Assert.That(args, Does.Contain("/tmp/aifactory-response-schema.json"));
        Assert.That(args, Does.Contain("gpt-6.1-terra"));
    }

    [Test]
    public void CodexExecOmitsHandoffToolWhenNoTargetsRemain()
    {
        var args = InvestigateCommand.CodexExecArguments("sandbox-123", new AgentDefinition
        {
            WorkspaceAccessMode = "workspace-write"
        }, "org", "project", 42);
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

    [Test]
    public void InvestigationRequiresSingleFileCli()
    {
        var error = Assert.Throws<InvalidOperationException>(() => InvestigateCommand.GetSandboxExecutablePath());
        Assert.That(error!.Message, Does.Contain("self-contained single-file"));
    }

    [Test]
    public async Task SandboxUploadStreamsBinaryWithoutTextConversion()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Ignore("This process test requires /bin/sh and sha256sum.");
        }

        byte[] bytes = [0, 255, 128, 10, 0, 42];
        using var input = new MemoryStream(bytes);
        var result = await InvestigateCommand.RunProcessAsync("/bin/sh", ["-c", "sha256sum"], null, null, null, CancellationToken.None, input);
        var expected = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
        Assert.That(result, Does.StartWith(expected));
    }

    [Test]
    public async Task CommittedHandoffRemainsRecognizedWhenRecipientHasAlreadyHandedOn()
    {
        var saved = new AgentHandoff("implementer", "Implement", "No deployment", new InvestigationWorkItem("title", "description"), ["planner", "reviewer", "implementer"]);
        using var provider = new HandoffProvider(saved, true);
        Assert.That(await InvestigateCommand.IsHandoffCommittedAsync(provider, 42, ["planner"], "reviewer", default), Is.True);
        Assert.That(await InvestigateCommand.IsHandoffCommittedAsync(provider, 42, ["planner"], "other", default), Is.False);
    }

    [Test]
    public async Task StateWithoutMatchingTagIsNotACommittedHandoff()
    {
        var saved = new AgentHandoff("reviewer", "Review", "No code", new InvestigationWorkItem("title", "description"), ["planner", "reviewer"]);
        using var provider = new HandoffProvider(saved, false);
        Assert.That(await InvestigateCommand.IsHandoffCommittedAsync(provider, 42, ["planner"], "reviewer", default), Is.False);
    }

    private sealed class HandoffProvider(AgentHandoff state, bool tagMatches) : IWorkItemProvider
    {
        public Task<AgentHandoff?> GetHandoffAsync(int id, CancellationToken cancellationToken) => Task.FromResult<AgentHandoff?>(state);
        public Task<bool> HasAgentTagAsync(int id, string agent, CancellationToken cancellationToken) => Task.FromResult(tagMatches && agent == state.Target);
        public Task<InvestigationWorkItem> GetAsync(int id, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task AddCommentAsync(int id, string text, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task SetStatusAsync(int id, Shared.Enums.InvestigationStatus status, CancellationToken cancellationToken) => throw new NotSupportedException();
        public void Dispose()
        {
        }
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
