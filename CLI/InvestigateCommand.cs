using System.CommandLine;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Shared.Enums;
using Shared.Agents;
using System.Text.Json;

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
        var command = new Command("investigate", "Investigate an Azure DevOps work item in a Docker cloud sandbox")
        {
            organization,
            project,
            itemId, repository, branch, startAgent
        };
        command.SetAction(async (result, cancellationToken) => await RunAsync(
            result.GetValue(organization)!, result.GetValue(project)!, result.GetValue(itemId),
            result.GetValue(repository)!, result.GetValue(branch)!, result.GetValue(startAgent) ?? "planner", cancellationToken));

        return command;
    }

    private static async Task<int> RunAsync(string organization, string project, int itemId, string repository, string branch, string startAgent, CancellationToken cancellationToken)
    {
        if (itemId <= 0 || string.IsNullOrWhiteSpace(organization) || string.IsNullOrWhiteSpace(project) || string.IsNullOrWhiteSpace(repository) || string.IsNullOrWhiteSpace(branch) || string.IsNullOrWhiteSpace(startAgent))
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
        Console.WriteLine($"Docker sandbox name: {sandbox}");

        try
        {
            var item = await provider.GetAsync(itemId, cancellationToken);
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
            using var toolStream = typeof(InvestigateCommand).Assembly.GetManifestResourceStream("CLI.ado_handoff.py")
                ?? throw new InvalidOperationException("The Azure DevOps handoff tool is missing.");
            using var toolReader = new StreamReader(toolStream);
            await RunProcessAsync(["--cloud", "--no-input", "exec", "-i", sandbox, "sh", "-c", "cat > /tmp/aifactory-ado-handoff.py"], await toolReader.ReadToEndAsync(cancellationToken), cancellationToken, displayOutput: false);
            await RunProcessAsync(["--cloud", "--no-input", "exec", "-i", sandbox, "sh", "-c", "umask 077; cat > /tmp/aifactory-ado-pat"], pat, cancellationToken, displayOutput: false);
            var result = await AgentOrchestrator.RunAsync(agents, startAgent, item,
                (agent, prompt, token) => RunAgentProcessAsync("sbx", CodexExecArguments(sandbox, agent, organization, project, itemId), prompt, Console.Error, token),
                (target, token) => provider.HasAgentTagAsync(itemId, target, token), cancellationToken);
            await provider.AddCommentAsync(itemId, $"AI Factory investigation {result.Status}:\n\n{result.Message}", cancellationToken);
            if (result.Status == "blocked")
            {
                await provider.SetStatusAsync(itemId, InvestigationStatus.Failed, cancellationToken);
                return 1;
            }
            await provider.SetStatusAsync(itemId, InvestigationStatus.Completed, cancellationToken);

            return 0;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or System.ComponentModel.Win32Exception or OperationCanceledException or System.Text.Json.JsonException)
        {
            Console.Error.WriteLine($"Investigation failed: {ex.Message}");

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
                "-c", "mcp_servers.ado_handoff.command=\"python3\"",
                "-c", "mcp_servers.ado_handoff.args=" + JsonSerializer.Serialize(new[] { "/tmp/aifactory-ado-handoff.py", organization, project, itemId.ToString(System.Globalization.CultureInfo.InvariantCulture), JsonSerializer.Serialize(agent.AllowedHandoffTargets) })
            ]);
        }

        arguments.AddRange(["-C", "/tmp/aifactory-repo", "--output-schema", "/tmp/aifactory-response-schema.json", "-"]);
        return arguments.ToArray();
    }

    internal static Task<string> RunAgentProcessAsync(string executable, string[] arguments, string prompt, TextWriter errorWriter, CancellationToken cancellationToken) =>
        RunProcessAsync(executable, arguments, prompt, null, errorWriter, cancellationToken);

    private static Task<string> RunProcessAsync(string[] arguments, string? input, CancellationToken cancellationToken, bool displayOutput = true) =>
        RunProcessAsync("sbx", arguments, input, displayOutput ? Console.Out : null, displayOutput ? Console.Error : null, cancellationToken);

    internal static async Task<string> RunProcessAsync(string executable, string[] arguments, string? input, TextWriter? outputWriter, TextWriter? errorWriter, CancellationToken cancellationToken)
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
                if (input is not null)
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
