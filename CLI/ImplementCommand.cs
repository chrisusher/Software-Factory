using System.CommandLine;
using System.Text.Json;
using Shared.Interfaces;
using Shared.Enums;
using Shared.WorkItems;

namespace CLI;

internal static class ImplementCommand
{
    internal static Command Create()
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
        var repository = new Option<string>("--repository")
        {
            Required = true
        };
        var targetBranch = new Option<string>("--target-branch")
        {
            Required = true
        };
        var source = new Option<string>("--source-directory")
        {
            Required = true
        };
        var commit = new Option<string>("--source-commit")
        {
            Required = true
        };
        var patch = new Option<string>("--patch-output")
        {
            Required = true
        };
        var verify = new Option<string>("--verification-command")
        {
            Required = true
        };
        var agent = new Option<string>("--agent")
        {
            Description = "Starting agent (default: planner)."
        };
        var handoffRevision = new Option<int>("--handoff-revision")
        {
            Description = "Work item revision that triggered this handoff."
        };
        var command = new Command("implement", "Run implementation agents, verify changes, and publish a draft pull request")
        {
            organization, project, itemId, repository, targetBranch, source, commit, patch, verify, agent, handoffRevision
        };
        command.SetAction(async (parse, token) => await RunAsync(parse.GetValue(organization)!, parse.GetValue(project)!,
            parse.GetValue(itemId), parse.GetValue(repository)!, parse.GetValue(targetBranch)!, parse.GetValue(source)!,
            parse.GetValue(commit)!, parse.GetValue(patch)!, parse.GetValue(verify)!, parse.GetValue(agent) ?? "planner",
            parse.GetValue(handoffRevision), token));

        return command;
    }

    private static async Task<int> RunAsync(string organization, string project, int itemId, string repository, string targetBranch,
        string source, string commit, string patch, string verificationCommand, string agent, int handoffRevision,
        CancellationToken cancellationToken)
    {
        var pat = Environment.GetEnvironmentVariable("ADO_PAT");
        var dockerId = Environment.GetEnvironmentVariable("DOCKER_ID");
        var dockerPat = Environment.GetEnvironmentVariable("DOCKER_PAT");

        if (itemId <= 0 || handoffRevision < 0 || string.IsNullOrWhiteSpace(organization) || string.IsNullOrWhiteSpace(project) || string.IsNullOrWhiteSpace(pat))
        {
            Console.Error.WriteLine("A positive work item ID, organization, project, and ADO_PAT are required.");

            return 1;
        }

        using IWorkItemProvider provider = new AzureDevOpsWorkItemProvider(organization, project, pat);
        var sessionStarted = false;
        string[]? baselineVisited = null;

        try
        {
            if (string.IsNullOrWhiteSpace(repository) || string.IsNullOrWhiteSpace(targetBranch) || string.IsNullOrWhiteSpace(source) ||
                string.IsNullOrWhiteSpace(commit) || string.IsNullOrWhiteSpace(patch) || string.IsNullOrWhiteSpace(verificationCommand) ||
                string.IsNullOrWhiteSpace(agent) || string.IsNullOrWhiteSpace(dockerId) || string.IsNullOrWhiteSpace(dockerPat))
            {
                throw new InvalidOperationException("Repository, target branch, source commit, verification command, DOCKER_ID and DOCKER_PAT are required.");
            }

            var item = await provider.GetAsync(itemId, cancellationToken);
            AgentHandoff? handoff = null;

            if (handoffRevision > 0)
            {
                handoff = await provider.GetHandoffAsync(itemId, cancellationToken)
                    ?? throw new InvalidOperationException("The work item has no saved handoff state.");

                if (handoff.Target != agent || !await provider.HasAgentTagAsync(itemId, agent, cancellationToken))
                {
                    Console.WriteLine("This handoff event is stale; the work item has moved to another agent.");

                    return 0;
                }

                item = handoff.Original;
            }

            await provider.SetStatusAsync(itemId, InvestigationStatus.Running, cancellationToken);
            await provider.AddCommentAsync(itemId, "AI Factory started implementing this work item.", cancellationToken);
            var agents = await AgentOrchestrator.LoadRegistryAsync(cancellationToken);
            await InvestigateCommand.RunProcessAsync("sbx", ["login", "--username", dockerId, "--password-stdin"], dockerPat + "\n", null, null, cancellationToken);
            baselineVisited = handoff?.Visited ?? [agent];
            var result = await ImplementationSandbox.RunAsync(source, commit, patch, verificationCommand,
                async (sandbox, token) =>
                {
                    return await AgentOrchestrator.RunAsync(agents, agent, item, handoff,
                        (definition, _, prompt, sessionToken) =>
                        {
                            sessionStarted = true;

                            return InvestigateCommand.RunAgentProcessAsync("sbx",
                                InvestigateCommand.CodexExecArguments(sandbox, definition), prompt, Console.Error, sessionToken);
                        },
                        async (pendingHandoff, sessionToken) =>
                        {
                            await provider.WriteHandoffAsync(itemId, pendingHandoff, sessionToken);

                            return true;
                        }, token, AgentWorkflow.Implementation);
                },
                cancellationToken, responseSchema: AgentOrchestrator.CreateResponseSchema(agents.Select(definition => definition.Id)));

            if (result.Status == AgentResultStatus.Handoff)
            {
                Console.WriteLine($"Handoff to {result.Target} recorded; the receiving agent will start in a separate pipeline and sandbox.");

                return 0;
            }

            if (result.Status == AgentResultStatus.Blocked)
            {
                await provider.AddCommentAsync(itemId, $"AI Factory implementation blocked:\n\n{result.Message}", cancellationToken);
                await provider.SetStatusAsync(itemId, InvestigationStatus.Failed, cancellationToken);
                Console.WriteLine(JsonSerializer.Serialize(result));

                return 1;
            }

            var patchContents = await File.ReadAllTextAsync(patch, cancellationToken);
            using var publisher = new AzureDevOpsPullRequestPublisher(organization, project, repository, pat);
            var publication = await publisher.PublishAsync(itemId, targetBranch, commit, patchContents, cancellationToken);
            await provider.AddCommentAsync(itemId, $"AI Factory implementation completed; the configured verification command passed.\n\n{result.Message}\n\nDraft pull request {(publication.Reused ? "reused" : "published")}: {publication.Url}", cancellationToken);
            await provider.SetStatusAsync(itemId, InvestigationStatus.Completed, cancellationToken);
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                result,
                publication
            }));

            return 0;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception or OperationCanceledException or JsonException or ArgumentException)
        {
            Console.Error.WriteLine($"Implementation failed: {ex.Message}");

            if (sessionStarted && baselineVisited is not null)
            {
                try
                {
                    using var checkTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

                    if (await InvestigateCommand.IsHandoffCommittedAsync(provider, itemId, baselineVisited, null, checkTimeout.Token))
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
                using var reportTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await provider.AddCommentAsync(itemId, $"AI Factory implementation failed. {ex.Message}", reportTimeout.Token);
                await provider.SetStatusAsync(itemId, InvestigationStatus.Failed, reportTimeout.Token);
            }
            catch (Exception reportError) when (reportError is HttpRequestException or IOException or InvalidOperationException or OperationCanceledException)
            {
                Console.Error.WriteLine($"Could not report implementation failure to the work item: {reportError.Message}");
            }

            return 1;
        }
    }
}
