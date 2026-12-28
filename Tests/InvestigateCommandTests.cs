using CLI;
using NUnit.Framework;

namespace Tests;

public class InvestigateCommandTests
{
    [Test]
    public void CodexExecUsesTerraWithHighReasoning()
    {
        Assert.That(InvestigateCommand.CodexExecArguments("sandbox-123"), Is.EqualTo(new[]
        {
            "--cloud", "--no-input", "exec", "-i", "sandbox-123", "codex", "exec",
            "--model", "gpt-6.1-terra", "--effort", "high", "--skip-git-repo-check", "-"
        }));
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
