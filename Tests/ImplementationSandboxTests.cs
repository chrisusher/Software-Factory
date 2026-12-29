using CLI;
using NUnit.Framework;
using Shared.Agents;
using Shared.Enums;
using Shared.WorkItems;

namespace Tests;

public class ImplementationSandboxTests
{
    [Test]
    public async Task Transfer_CommitAndVerifiedBinaryOrNewFileChanges_ExportsApplicablePatch()
    {
        using var fixture = await Fixture.CreateAsync();
        var patch = Path.Combine(fixture.Root, "changes.patch");
        await File.WriteAllTextAsync(Path.Combine(fixture.Source, "tracked.txt"), "dirty runner change");
        var result = await ImplementationSandbox.RunAsync(fixture.Source, fixture.Commit, patch,
            "test -f exported.txt && test \"$(cat tracked.txt)\" = sandbox && printf checked > verification.txt",
            async (_, token) =>
            {
                Assert.That(await File.ReadAllTextAsync(Path.Combine(fixture.Workspace, "tracked.txt"), token), Is.EqualTo("original"));
                Assert.That(File.Exists(Path.Combine(fixture.Workspace, "exported.txt")), Is.True, "export-ignore must not drop tracked files");
                await File.WriteAllTextAsync(Path.Combine(fixture.Workspace, "tracked.txt"), "sandbox", token);
                await File.WriteAllBytesAsync(Path.Combine(fixture.Workspace, "binary.dat"), [0, 255, 1, 128], token);
                await File.WriteAllBytesAsync(Path.Combine(fixture.Workspace, "latin.txt"), [99, 97, 102, 233, 10], token);
                await File.WriteAllTextAsync(Path.Combine(fixture.Workspace, "added.txt"), "new", token);
                await Fixture.Process("git", ["-C", fixture.Workspace, "add", "."]);
                await Fixture.Process("git", ["-C", fixture.Workspace, "-c", "user.name=Test", "-c", "user.email=test@example.com", "commit", "--quiet", "-m", "agent commit"]);

                return new AgentResult(AgentResultStatus.Completed, "done", null);
            }, default, fixture.RunAsync);
        Assert.That(result.Status, Is.EqualTo(AgentResultStatus.Completed));
        Assert.That(fixture.Removed, Is.True);
        Assert.That(fixture.TemporaryDirectory, Does.Not.Exist);
        await Fixture.Process("git", ["-C", fixture.Source, "reset", "--hard", fixture.Commit]);
        await Fixture.Process("git", ["-C", fixture.Source, "apply", "--check", patch]);
        await Fixture.Process("git", ["-C", fixture.Source, "apply", patch]);
        Assert.Multiple(() =>
        {
            Assert.That(File.ReadAllText(Path.Combine(fixture.Source, "tracked.txt")), Is.EqualTo("sandbox"));
            Assert.That(File.ReadAllBytes(Path.Combine(fixture.Source, "binary.dat")), Is.EqualTo(new byte[] { 0, 255, 1, 128 }));
            Assert.That(File.ReadAllBytes(Path.Combine(fixture.Source, "latin.txt")), Is.EqualTo(new byte[] { 99, 97, 102, 233, 10 }));
            Assert.That(File.ReadAllText(Path.Combine(fixture.Source, "added.txt")), Is.EqualTo("new"));
            Assert.That(File.ReadAllText(Path.Combine(fixture.Source, "verification.txt")), Is.EqualTo("checked"));
        });
    }

    [Test]
    public async Task Transfer_Sha256RepositorySnapshot_UsesMatchingObjectFormat()
    {
        using var fixture = await Fixture.CreateAsync("sha256");
        var patch = Path.Combine(fixture.Root, "changes.patch");
        var result = await ImplementationSandbox.RunAsync(fixture.Source, fixture.Commit, patch, "true",
            (_, _) => Task.FromResult(new AgentResult(AgentResultStatus.Completed, "done", null)), default, fixture.RunAsync);
        Assert.Multiple(() =>
        {
            Assert.That(fixture.Commit, Has.Length.EqualTo(64));
            Assert.That(result.Status, Is.EqualTo(AgentResultStatus.Completed));
            Assert.That(fixture.Removed, Is.True);
        });
    }

    [TestCase("transfer")]
    [TestCase("create")]
    [TestCase("verification")]
    [TestCase("export")]
    [TestCase("cancel")]
    [TestCase("cleanup")]
    public async Task TransferFailureOrCancellation_AnyTransferVerificationOrCleanupFailure_RemovesTemporaryFilesWithoutPatch(string failure)
    {
        using var fixture = await Fixture.CreateAsync();
        fixture.Failure = failure;
        var patch = Path.Combine(fixture.Root, "changes.patch");
        Assert.CatchAsync<Exception>(async () => await ImplementationSandbox.RunAsync(fixture.Source, fixture.Commit, patch, "true",
            (_, _) => failure == "cancel" ? throw new OperationCanceledException() : Task.FromResult(new AgentResult(AgentResultStatus.Completed, "done", null)),
            default, fixture.RunAsync));
        Assert.Multiple(() =>
        {
            Assert.That(fixture.Removed, Is.True);
            Assert.That(fixture.TemporaryDirectory, Does.Not.Exist);
            Assert.That(patch, Does.Not.Exist);
        });
    }

    [Test]
    public async Task Run_AgentBlocker_SkipsVerificationAndPatchExport()
    {
        using var fixture = await Fixture.CreateAsync();
        var patch = Path.Combine(fixture.Root, "changes.patch");
        var result = await ImplementationSandbox.RunAsync(fixture.Source, fixture.Commit, patch, "exit 42",
            (_, _) => Task.FromResult(new AgentResult(AgentResultStatus.Blocked, "blocked", null)), default, fixture.RunAsync);
        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(AgentResultStatus.Blocked));
            Assert.That(patch, Does.Not.Exist);
            Assert.That(fixture.Removed, Is.True);
        });
    }

    [Test]
    public void CodexInvocation_SharedWorkspaceAndAgentAccess_RequiresNoHandoffCredentials()
    {
        var args = ImplementationSandbox.CodexArguments("sandbox", new AgentDefinition { WorkspaceAccessMode = "workspace-write" });
        Assert.Multiple(() =>
        {
            Assert.That(args, Does.Contain("/tmp/aifactory-repo").And.Contain("workspace-write"));
            Assert.That(args, Has.None.Contains("ado_handoff"));
        });
    }

    private sealed class Fixture : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "aifactory-test-" + Guid.NewGuid().ToString("N"));
        public string Source => Path.Combine(Root, "source");
        public string Workspace => Path.Combine(Root, "sandbox", "repo");
        public string Commit { get; private set; } = "";
        public string? TemporaryDirectory
        {
            get; private set;
        }
        public bool Removed
        {
            get; private set;
        }
        public string? Failure
        {
            get; set;
        }

        public static async Task<Fixture> CreateAsync(string objectFormat = "sha1")
        {
            if (OperatingSystem.IsWindows())
                Assert.Ignore("Requires Git, tar, and a POSIX shell.");
            var f = new Fixture();
            Directory.CreateDirectory(f.Source);
            await Process("git", ["-C", f.Source, "init", "--quiet", "--object-format", objectFormat]);
            await Process("git", ["-C", f.Source, "config", "user.name", "Test"]);
            await Process("git", ["-C", f.Source, "config", "user.email", "test@example.com"]);
            await File.WriteAllTextAsync(Path.Combine(f.Source, "tracked.txt"), "original");
            await File.WriteAllTextAsync(Path.Combine(f.Source, "exported.txt"), "tracked despite export-ignore");
            await File.WriteAllTextAsync(Path.Combine(f.Source, ".gitattributes"), "exported.txt export-ignore\n");
            await File.WriteAllBytesAsync(Path.Combine(f.Source, "binary.dat"), [0, 1, 2]);
            await Process("git", ["-C", f.Source, "add", "."]);
            await Process("git", ["-C", f.Source, "commit", "--quiet", "-m", "base"]);
            f.Commit = (await Process("git", ["-C", f.Source, "rev-parse", "HEAD"])).Trim();

            return f;
        }

        public async Task<string> RunAsync(string executable, string[] args, string? input, Stream? stream, CancellationToken token)
        {
            if (executable == "tar")
                TemporaryDirectory = Path.GetDirectoryName(args[3]);

            if (executable != "sbx")
                return await InvestigateCommand.RunProcessAsync(executable, args, input, null, null, token, stream);

            if (executable == "git" && args.Contains("init") && Failure is null)
                return await InvestigateCommand.RunProcessAsync(executable, args, input, null, null, token, stream);

            if (args.Contains("run"))
            {
                Directory.CreateDirectory(Path.Combine(Root, "sandbox"));

                if (Failure == "create")
                    throw new InvalidOperationException("injected creation failure");

                return "";
            }

            if (args.Contains("rm"))
            {
                Removed = true;
                Directory.Delete(Path.Combine(Root, "sandbox"), true);

                if (Failure == "cleanup")
                    throw new InvalidOperationException("injected cleanup failure");

                return "";
            }
            var script = args[7];

            if ((Failure == "transfer" && stream is not null) || (Failure == "verification" && script.Contains("sh -c \"$1\"")) ||
                (Failure == "export" && script.Contains("git diff --cached")))
                throw new InvalidOperationException("injected failure");
            script = script.Replace("/tmp/aifactory-source", Path.Combine(Root, "sandbox", "source"), StringComparison.Ordinal)
                .Replace("/tmp/aifactory-repo", Workspace, StringComparison.Ordinal)
                .Replace("/tmp/aifactory-response-schema.json", Path.Combine(Root, "sandbox", "schema.json"), StringComparison.Ordinal);
            var shellArgs = new[] { "-c", script }.Concat(args.Skip(8)).ToArray();

            return await InvestigateCommand.RunProcessAsync("sh", shellArgs, input, null, null, token, stream);
        }

        public static Task<string> Process(string command, string[] args) => InvestigateCommand.RunProcessAsync(command, args, null, null, null, default);
        public void Dispose() => Directory.Delete(Root, true);
    }
}
