using System.CommandLine;
using System.Text.Json;
using Shared.Interfaces;
using Shared.Enums;

namespace CLI;

internal static class ImplementCommand
{
    internal static Command Create()
    {
        var organization = new Option<string>("--organization") { Required = true };
        var project = new Option<string>("--project") { Required = true };
        var itemId = new Option<int>("--work-item-id") { Required = true };
        var source = new Option<string>("--source-directory") { Required = true };
        var commit = new Option<string>("--source-commit") { Required = true };
        var patch = new Option<string>("--patch-output") { Required = true };
        var verify = new Option<string>("--verification-command") { Required = true };
        var agent = new Option<string>("--agent") { Description = "Starting agent (default: planner)." };
        var command = new Command("implement", "Run implementation agents in a sandbox and export a verified patch")
        {
            organization, project, itemId, source, commit, patch, verify, agent
        };
        command.SetAction(async (parse, token) => await RunAsync(parse.GetValue(organization)!, parse.GetValue(project)!,
            parse.GetValue(itemId), parse.GetValue(source)!, parse.GetValue(commit)!, parse.GetValue(patch)!,
            parse.GetValue(verify)!, parse.GetValue(agent) ?? "planner", token));

        return command;
    }

    private static async Task<int> RunAsync(string organization, string project, int itemId, string source, string commit,
        string patch, string verificationCommand, string agent, CancellationToken cancellationToken)
    {
        var pat = Environment.GetEnvironmentVariable("ADO_PAT");
        var dockerId = Environment.GetEnvironmentVariable("DOCKER_ID");
        var dockerPat = Environment.GetEnvironmentVariable("DOCKER_PAT");

        if (itemId <= 0 || string.IsNullOrWhiteSpace(organization) || string.IsNullOrWhiteSpace(project) ||
            string.IsNullOrWhiteSpace(agent) || string.IsNullOrWhiteSpace(pat) || string.IsNullOrWhiteSpace(dockerId) || string.IsNullOrWhiteSpace(dockerPat))
        {
            Console.Error.WriteLine("A work item, organization, project, ADO_PAT, DOCKER_ID and DOCKER_PAT are required.");

            return 1;
        }

        try
        {
            using IWorkItemProvider provider = new AzureDevOpsWorkItemProvider(organization, project, pat);
            var item = await provider.GetAsync(itemId, cancellationToken);
            var agents = await AgentOrchestrator.LoadRegistryAsync(cancellationToken);
            await InvestigateCommand.RunProcessAsync("sbx", ["login", "--username", dockerId, "--password-stdin"], dockerPat + "\n", null, null, cancellationToken);
            var result = await ImplementationSandbox.RunAsync(source, commit, patch, verificationCommand,
                (sandbox, token) => ImplementationOrchestrator.RunAsync(agents, agent, item,
                    (definition, prompt, sessionToken) => InvestigateCommand.RunAgentProcessAsync("sbx", ImplementationSandbox.CodexArguments(sandbox, definition), prompt, Console.Error, sessionToken), token), cancellationToken);
            Console.WriteLine(JsonSerializer.Serialize(result));

            return result.Status == AgentResultStatus.Completed ? 0 : 1;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception or OperationCanceledException or JsonException or ArgumentException)
        {
            Console.Error.WriteLine($"Implementation failed: {ex.Message}");

            return 1;
        }
    }
}
