using System.Text.RegularExpressions;
using Shared.Agents;
using Shared.Enums;

namespace CLI;

internal static class ImplementationSandbox
{
    internal delegate Task<string> ProcessRunner(string executable, string[] arguments, string? input, Stream? inputStream, CancellationToken cancellationToken);

    internal static Task<string> RunProcessAsync(string executable, string[] arguments, string? input, Stream? inputStream, CancellationToken cancellationToken) =>
        InvestigateCommand.RunProcessAsync(executable, arguments, input, null, Console.Error, cancellationToken, inputStream);

    internal static async Task<AgentResult> RunAsync(string sourceDirectory, string sourceCommit, string patchPath, string verificationCommand,
        Func<string, CancellationToken, Task<AgentResult>> runAgents, CancellationToken cancellationToken, ProcessRunner? run = null, string? responseSchema = null)
    {
        run ??= RunProcessAsync;
        sourceDirectory = Path.GetFullPath(sourceDirectory);
        patchPath = Path.GetFullPath(patchPath);

        if (!Regex.IsMatch(sourceCommit, @"\A(?:[0-9a-f]{40}|[0-9a-f]{64})\z", RegexOptions.CultureInvariant) || string.IsNullOrWhiteSpace(verificationCommand))
        {
            throw new InvalidOperationException("A full lowercase source commit and verification command are required.");
        }

        if (File.Exists(patchPath))
        {
            throw new IOException("The patch destination already exists.");
        }
        var resolved = (await run("git", ["-C", sourceDirectory, "rev-parse", "--verify", sourceCommit + "^{commit}"], null, null, cancellationToken)).Trim();

        if (!string.Equals(resolved, sourceCommit, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The source commit could not be verified.");
        }
        var objectFormat = (await run("git", ["-C", sourceDirectory, "rev-parse", "--show-object-format"], null, null, cancellationToken)).Trim();

        if (objectFormat is not ("sha1" or "sha256"))
        {
            throw new InvalidOperationException("The source repository uses an unsupported Git object format.");
        }
        var tree = await run("git", ["-C", sourceDirectory, "ls-tree", "-r", sourceCommit], null, null, cancellationToken);

        if (tree.Split('\n').Any(line => line.StartsWith("160000 ", StringComparison.Ordinal)))
        {
            throw new InvalidOperationException("Repositories containing submodules are not supported by sandbox transfer.");
        }

        var temporary = Path.Combine(Path.GetTempPath(), "aifactory-source-" + Guid.NewGuid().ToString("N"));
        var sandbox = "aifactory-implement-" + Guid.NewGuid().ToString("N");
        var attempted = false;
        string? patch = null;
        AgentResult? result = null;

        try
        {
            if (OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(temporary);
            }
            else
            {
                Directory.CreateDirectory(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            var gitDirectory = Path.Combine(temporary, "source.git");
            var archive = Path.Combine(temporary, "source.tar");
            await run("git", ["init", "--bare", "--quiet", "--object-format", objectFormat, gitDirectory], null, null, cancellationToken);
            await run("git", ["-C", gitDirectory, "-c", "protocol.file.allow=always", "fetch", "--quiet", "--depth=1", "--no-tags", sourceDirectory, sourceCommit], null, null, cancellationToken);
            await run("git", ["-C", gitDirectory, "update-ref", "refs/heads/snapshot", "FETCH_HEAD"], null, null, cancellationToken);
            await run("git", ["-C", gitDirectory, "symbolic-ref", "HEAD", "refs/heads/snapshot"], null, null, cancellationToken);
            await run("tar", ["-C", gitDirectory, "-cf", archive, "."], null, null, cancellationToken);
            attempted = true;
            await run("sbx", ["--cloud", "--no-input", "run", "--detach", "--new", "codex", "--name", sandbox], null, null, cancellationToken);
            await using (var input = File.OpenRead(archive))
            {
                await run("sbx", ["--cloud", "--no-input", "exec", "-i", sandbox, "sh", "-c",
                    "set -eu; mkdir /tmp/aifactory-source; tar -xf - -C /tmp/aifactory-source; git clone --quiet --no-local /tmp/aifactory-source /tmp/aifactory-repo; test \"$(git -C /tmp/aifactory-repo rev-parse HEAD)\" = \"$1\"; rm -rf /tmp/aifactory-source", "sh", sourceCommit], null, input, cancellationToken);
            }
            await run("sbx", ["--cloud", "--no-input", "exec", "-i", sandbox, "sh", "-c", "cat > /tmp/aifactory-response-schema.json"],
                responseSchema ?? AgentOrchestrator.ResponseSchema, null, cancellationToken);
            result = await runAgents(sandbox, cancellationToken);

            if (result.Status == AgentResultStatus.Completed)
            {
                await run("sbx", ["--cloud", "--no-input", "exec", "-i", sandbox, "sh", "-c", "set -eu; cd /tmp/aifactory-repo; sh -c \"$1\"", "sh", verificationCommand], null, null, cancellationToken);
                patch = await run("sbx", ["--cloud", "--no-input", "exec", "-i", sandbox, "sh", "-c",
                    "set -eu; cd /tmp/aifactory-repo; git add -A -- .; git diff --cached --binary --full-index --no-ext-diff --no-textconv \"$1\" -- | base64 | tr -d '\\n'", "sh", sourceCommit], null, null, cancellationToken);
            }
        }
        finally
        {
            try
            {
                if (attempted)
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                    await run("sbx", ["--cloud", "--no-input", "rm", "--force", sandbox], null, null, timeout.Token);
                }
            }
            finally
            {
                if (Directory.Exists(temporary))
                {
                    Directory.Delete(temporary, true);
                }
            }
        }

        if (patch is not null)
        {
            var temporaryPatch = Path.Combine(Path.GetDirectoryName(patchPath)!, ".aifactory-patch-" + Guid.NewGuid().ToString("N"));

            try
            {
                var options = new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.Write,
                    Share = FileShare.None
                };

                if (!OperatingSystem.IsWindows())
                {
                    options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                }
                await using (var stream = new FileStream(temporaryPatch, options))
                {
                    await stream.WriteAsync(Convert.FromBase64String(patch), cancellationToken);
                }
                cancellationToken.ThrowIfCancellationRequested();
                File.Move(temporaryPatch, patchPath);
            }
            finally
            {
                File.Delete(temporaryPatch);
            }
        }

        return result ?? throw new InvalidOperationException("No agent result was returned.");
    }

    internal static string[] CodexArguments(string sandbox, AgentDefinition agent) =>
    [
        "--cloud", "--no-input", "exec", "-i", sandbox, "codex", "exec",
        "--model", InvestigateCommand.DefaultModel, "--effort", InvestigateCommand.DefaultReasoningEffort,
        "--sandbox", agent.WorkspaceAccessMode, "-c", "approval_policy=\"never\"", "-C", "/tmp/aifactory-repo",
        "--output-schema", "/tmp/aifactory-response-schema.json", "-"
    ];
}
