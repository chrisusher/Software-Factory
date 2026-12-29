using System.CommandLine;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Shared.Enums;
using Shared.Agents;
using System.Text.Json;
using Shared.Interfaces;
using Shared.WorkItems;

namespace CLI;

internal static class InvestigateCommand
{
    internal const string DefaultModel = "gpt-6.1-terra";
    internal const string DefaultReasoningEffort = "high";

    public static Command Create()
    {
        var organization = new Option<string>("--organization")
        {
            Required = true
        };
        var project = new Option<string>("--project")
        {
            Required = true
        };
        var itemId = new Option<int>("--work-item-id")
        {
            Required = true
        };
        var repository = new Option<string>("--repository") { Required = true };
        var branch = new Option<string>("--branch") { Required = true };
        var startAgent = new Option<string>("--agent") { Description = "Starting agent (default: planner)." };
        var handoffRevision = new Option<int>("--handoff-revision") { Description = "Work item revision that triggered this handoff." };
        var patchOutput = new Option<string?>("--patch-output") { Description = "Write the completed agent's binary Git patch and source commit for runner publication." };
        var command = new Command("investigate", "Investigate an Azure DevOps work item in a Docker cloud sandbox")
        {
            organization,
            project,
            itemId, repository, branch, startAgent, handoffRevision, patchOutput
        };
        command.SetAction(async (result, cancellationToken) => await RunAsync(
            result.GetValue(organization)!, result.GetValue(project)!, result.GetValue(itemId),
            result.GetValue(repository)!, result.GetValue(branch)!, result.GetValue(startAgent) ?? "planner", result.GetValue(handoffRevision), result.GetValue(patchOutput), cancellationToken));

        return command;
    }

    private static async Task<int> RunAsync(string organization, string project, int itemId, string repository, string branch, string startAgent, int handoffRevision, string? patchOutput, CancellationToken cancellationToken)
    {
        if (handoffRevision < 0 || itemId <= 0 || string.IsNullOrWhiteSpace(organization) || string.IsNullOrWhiteSpace(project) || string.IsNullOrWhiteSpace(repository) || string.IsNullOrWhiteSpace(branch) || string.IsNullOrWhiteSpace(startAgent))
        {
            Console.Error.WriteLine("Organization, project, and a positive work item ID are required.");

            return 1;
        }

        var pat = Environment.GetEnvironmentVariable("ADO_PAT");
        var dockerId = Environment.GetEnvironmentVariable("DOCKER_ID");
        var dockerPat = Environment.GetEnvironmentVariable("DOCKER_PAT");

        if (string.IsNullOrWhiteSpace(pat) || string.IsNullOrWhiteSpace(dockerId) || string.IsNullOrWhiteSpace(dockerPat))
        {
            Console.Error.WriteLine("ADO_PAT, DOCKER_ID and DOCKER_PAT must be configured.");

            return 1;
        }

        using IWorkItemProvider provider = new AzureDevOpsWorkItemProvider(organization, project, pat);
        var sandbox = $"aifactory-{itemId}-{Guid.NewGuid():N}";
        string? sandboxId = null;
        var sandboxAttempted = false;
        var sessionStarted = false;
        string[]? baselineVisited = null;
        Console.WriteLine($"Docker sandbox name: {sandbox}");

        try
        {
            var item = await provider.GetAsync(itemId, cancellationToken);
            AgentHandoff? handoff = null;

            if (handoffRevision > 0)
            {
                handoff = await provider.GetHandoffAsync(itemId, cancellationToken)
                    ?? throw new InvalidOperationException("The work item has no saved handoff state.");

                if (handoff.Target != startAgent || !await provider.HasAgentTagAsync(itemId, startAgent, cancellationToken))
                {
                    Console.WriteLine("This handoff event is stale; the work item has moved to another agent.");

                    return 0;
                }
            }
            var agents = await AgentOrchestrator.LoadRegistryAsync(cancellationToken);
            await provider.SetStatusAsync(itemId, InvestigationStatus.Running, cancellationToken);
            await provider.AddCommentAsync(itemId, "AI Factory started investigating this work item.", cancellationToken);

            await RunProcessAsync(["login", "--username", dockerId, "--password-stdin"], dockerPat + "\n", cancellationToken, displayOutput: false);
            sandboxAttempted = true;
            var creationOutput = await RunProcessAsync(["--cloud", "--no-input", "run", "--detach", "--new", "codex", "--name", sandbox], null, cancellationToken);
            var match = Regex.Match(creationOutput, @"\bsbx_[A-Za-z0-9_-]+\b");
            sandboxId = match.Success ? match.Value : null;
            Console.WriteLine($"Docker sandbox started: name={sandbox}, id={sandboxId ?? "unavailable"}");
            var repoUrl = $"https://dev.azure.com/{Uri.EscapeDataString(organization)}/{Uri.EscapeDataString(project)}/_git/{Uri.EscapeDataString(repository)}";
            var auth = Convert.ToBase64String(Encoding.UTF8.GetBytes($":{pat}"));
            await RunProcessAsync(["--cloud", "--no-input", "exec", "-i", sandbox, "sh", "-c",
                "read -r auth; git -c http.extraheader=\"AUTHORIZATION: basic $auth\" clone --branch \"$1\" -- \"$2\" /tmp/aifactory-repo", "sh", branch, repoUrl], auth + "\n", cancellationToken, displayOutput: false);
            await RunProcessAsync(["--cloud", "--no-input", "exec", "-i", sandbox, "sh", "-c", "cat > /tmp/aifactory-response-schema.json"], AgentOrchestrator.ResponseSchema, cancellationToken, displayOutput: false);

            var executablePath = GetSandboxExecutablePath();
            await using (var executable = File.OpenRead(executablePath))
            {
                await RunProcessAsync("sbx", ["--cloud", "--no-input", "exec", "-i", sandbox, "sh", "-c",
                    "umask 077; cat > /tmp/aifactory-handoff; chmod 700 /tmp/aifactory-handoff"],
                    null, null, Console.Error, cancellationToken, executable);
            }
            await RunProcessAsync(["--cloud", "--no-input", "exec", "-i", sandbox, "sh", "-c", "umask 077; cat > /tmp/aifactory-ado-pat"], pat, cancellationToken, displayOutput: false);
            baselineVisited = handoff?.Visited ?? [startAgent];
            var result = await AgentOrchestrator.RunAsync(agents, startAgent, item, handoff,
                async (agent, context, prompt, token) =>
                {
                    await RunProcessAsync(["--cloud", "--no-input", "exec", "-i", sandbox, "sh", "-c", "umask 077; cat > /tmp/aifactory-handoff-context.json"],
                        JsonSerializer.Serialize(context), token, displayOutput: false);
                    sessionStarted = true;

                    return await RunAgentProcessAsync("sbx", CodexExecArguments(sandbox, agent, organization, project, itemId), prompt, Console.Error, token);
                },
                (target, token) => IsHandoffCommittedAsync(provider, itemId, baselineVisited, target, token), cancellationToken);

            if (result.Status != "handoff" && await IsHandoffCommittedAsync(provider, itemId, baselineVisited, null, cancellationToken))
            {
                throw new InvalidOperationException("The agent committed a handoff but did not return a handoff response.");
            }

            if (result.Status == "handoff")
            {
                Console.WriteLine($"Handoff to {result.Target} recorded; a separate pipeline will start the receiving agent.");

                return 0;
            }
            await provider.AddCommentAsync(itemId, $"AI Factory investigation {result.Status}:\n\n{result.Message}", cancellationToken);

            if (result.Status == "blocked")
            {
                await provider.SetStatusAsync(itemId, InvestigationStatus.Failed, cancellationToken);

                return 1;
            }

            if (!string.IsNullOrWhiteSpace(patchOutput))
            {
                var baseCommit = await RunProcessAsync(["--cloud", "--no-input", "exec", "-i", sandbox, "git", "-C", "/tmp/aifactory-repo", "rev-parse", "HEAD"], null, cancellationToken, displayOutput: false);
                var patch = await RunProcessAsync(["--cloud", "--no-input", "exec", "-i", sandbox, "git", "-C", "/tmp/aifactory-repo", "diff", "--binary", "HEAD"], null, cancellationToken, displayOutput: false);
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(patchOutput))!);
                await File.WriteAllTextAsync(patchOutput, JsonSerializer.Serialize(new PatchHandoff(baseCommit.Trim(), patch)), cancellationToken);
            }

            await provider.AddCommentAsync(itemId, $"AI Factory investigation completed: {result.Message}", cancellationToken);
            await provider.SetStatusAsync(itemId, InvestigationStatus.Completed, cancellationToken);

            return 0;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or System.ComponentModel.Win32Exception or OperationCanceledException or System.Text.Json.JsonException)
        {
            Console.Error.WriteLine($"Investigation failed: {ex.Message}");

            if (sessionStarted && baselineVisited is not null)
            {
                try
                {
                    using var checkTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

                    if (await IsHandoffCommittedAsync(provider, itemId, baselineVisited, null, checkTimeout.Token))
                    {
                        Console.Error.WriteLine("The handoff was already committed; leaving the receiving pipeline's status unchanged.");

                        return 1;
                    }
                }
                catch (Exception checkError) when (checkError is HttpRequestException or IOException or InvalidOperationException or OperationCanceledException or JsonException)
                {
                    Console.Error.WriteLine($"Could not determine whether a handoff was committed; leaving the work item status unchanged: {checkError.Message}");

                    return 1;
                }
            }

            try
            {
                using var failureTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await provider.AddCommentAsync(itemId, "AI Factory investigation failed. See the pipeline run for details.", failureTimeout.Token);
                await provider.SetStatusAsync(itemId, InvestigationStatus.Failed, failureTimeout.Token);
            }
            catch (Exception reportError) when (reportError is HttpRequestException or IOException or InvalidOperationException or OperationCanceledException)
            {
                Console.Error.WriteLine($"Could not report failure to the work item: {reportError.Message}");
            }

            return 1;
        }
        finally
        {
            if (sandboxAttempted)
            {
                try
                {
                    using var cleanupTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                    await RunProcessAsync(["--cloud", "--no-input", "rm", "--force", sandbox], null, cleanupTimeout.Token);
                }
                catch (Exception cleanupError) when (cleanupError is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or OperationCanceledException)
                {
                    Console.Error.WriteLine($"Could not remove Docker sandbox {sandbox}: {cleanupError.Message}");
                }
            }

            Console.WriteLine($"Docker sandbox finished: name={sandbox}, id={sandboxId ?? "unavailable"}");
        }
    }

    private sealed record PatchHandoff(string BaseCommit, string Patch);

    internal static string GetSandboxExecutablePath()
    {
#if AIFACTORY_SINGLE_FILE
        return Environment.ProcessPath ?? throw new InvalidOperationException("The CLI executable path is unavailable.");
#else
        throw new InvalidOperationException("Investigations require the self-contained single-file CLI produced by Scripts/Publish-Build.ps1.");
#endif
    }

    internal static async Task<bool> IsHandoffCommittedAsync(IWorkItemProvider provider, int itemId, string[] baselineVisited, string? target, CancellationToken cancellationToken)
    {
        var saved = await provider.GetHandoffAsync(itemId, cancellationToken);

        if (saved?.Visited is null || saved.Visited.Length <= baselineVisited.Length ||
            !saved.Visited.Take(baselineVisited.Length).SequenceEqual(baselineVisited, StringComparer.Ordinal) ||
            (target is not null && saved.Visited[baselineVisited.Length] != target) ||
            saved.Visited[^1] != saved.Target || string.IsNullOrWhiteSpace(saved.Instructions) || string.IsNullOrWhiteSpace(saved.OutOfScope))
        {
            return false;
        }

        return await provider.HasAgentTagAsync(itemId, saved.Target, cancellationToken);
    }

    internal static string[] CodexExecArguments(string sandbox, AgentDefinition agent, string organization, string project, int itemId)
    {
        List<string> arguments =
        [
            "--cloud", "--no-input", "exec", "-i", sandbox, "codex", "exec",
            "--model", DefaultModel, "--effort", DefaultReasoningEffort, "--sandbox", agent.WorkspaceAccessMode, "-c", "approval_policy=\"never\""
        ];

        if (agent.AllowedHandoffTargets.Length > 0)
        {
            arguments.AddRange([
                "-c", "mcp_servers.ado_handoff.command=\"/tmp/aifactory-handoff\"",
                "-c", "mcp_servers.ado_handoff.args=" + JsonSerializer.Serialize(new[] { "ado-handoff-mcp", organization, project, itemId.ToString(System.Globalization.CultureInfo.InvariantCulture), JsonSerializer.Serialize(agent.AllowedHandoffTargets), "/tmp/aifactory-handoff-context.json" })
            ]);
        }

        arguments.AddRange(["-C", "/tmp/aifactory-repo", "--output-schema", "/tmp/aifactory-response-schema.json", "-"]);

        return arguments.ToArray();
    }

    internal static Task<string> RunAgentProcessAsync(string executable, string[] arguments, string prompt, TextWriter errorWriter, CancellationToken cancellationToken) =>
        RunProcessAsync(executable, arguments, prompt, null, errorWriter, cancellationToken);

    private static Task<string> RunProcessAsync(string[] arguments, string? input, CancellationToken cancellationToken, bool displayOutput = true) =>
        RunProcessAsync("sbx", arguments, input, displayOutput ? Console.Out : null, displayOutput ? Console.Error : null, cancellationToken);

    internal static async Task<string> RunProcessAsync(string executable, string[] arguments, string? input, TextWriter? outputWriter, TextWriter? errorWriter, CancellationToken cancellationToken, Stream? inputStream = null)
    {
        var start = new ProcessStartInfo(executable)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start sbx.");
        var output = CopyOutputAsync(process.StandardOutput, outputWriter, cancellationToken);
        var error = CopyOutputAsync(process.StandardError, errorWriter, cancellationToken);

        try
        {
            IOException? inputError = null;

            try
            {
                if (inputStream is not null)
                {
                    await inputStream.CopyToAsync(process.StandardInput.BaseStream, cancellationToken);
                }
                else if (input is not null)
                {
                    await process.StandardInput.WriteAsync(input.AsMemory(), cancellationToken);
                }

                process.StandardInput.Close();
            }
            catch (IOException ex)
            {
                // A process can exit before reading its input; still drain its diagnostics and exit code.
                inputError = ex;
            }

            await process.WaitForExitAsync(cancellationToken);
            var stdout = await output;
            await error;

            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException($"{executable} command failed with exit code {process.ExitCode}.");
            }

            if (inputError is not null)
            {
                throw new IOException($"Could not write input to {executable}.", inputError);
            }

            return stdout;
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                process.Kill(true);
            }

            throw;
        }
    }

    private static async Task<string> CopyOutputAsync(StreamReader reader, TextWriter? writer, CancellationToken cancellationToken)
    {
        var content = new StringBuilder();
        var buffer = new char[4096];
        int count;

        while ((count = await reader.ReadAsync(buffer.AsMemory(), cancellationToken)) > 0)
        {
            content.Append(buffer, 0, count);

            if (writer is not null)
            {
                await writer.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                await writer.FlushAsync(cancellationToken);
            }
        }

        return content.ToString();
    }
}
