using System.CommandLine;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CLI;

internal static class SetupCommand
{
    public static Command CreateCommand()
    {
        var organization = new Option<string>("--organization")
        {
            Required = true,
            Description = "Azure DevOps organization name."
        };
        var project = new Option<string>("--project")
        {
            Required = true,
            Description = "Azure DevOps project name or ID."
        };
        var repository = new Option<string>("--repository")
        {
            Required = true,
            Description = "Existing Azure Repos Git repository name or ID."
        };
        var branch = new Option<string>("--branch")
        {
            Required = true,
            Description = "Existing branch for the pipeline YAML."
        };
        var webhook = new Option<string>("--webhook-url")
        {
            Required = true,
            Description = "HTTPS URL of the deployed work item webhook Function."
        };
        var username = new Option<string>("--webhook-user")
        {
            Required = true,
            Description = "Webhook basic authentication username."
        };
        var pool = new Option<string>("--pool")
        {
            Required = true,
            Description = "Self-hosted Linux agent pool with sbx installed."
        };
        var buildsUrl = new Option<string>("--builds-url")
        {
            Required = true,
            Description = "HTTPS URL of the public builds container."
        };
        var command = new Command("ado-setup", "Set up work item investigation in Azure DevOps")
        {
            organization,
            project,
            repository,
            branch,
            webhook,
            username,
            pool,
            buildsUrl
        };
        command.SetAction(async (result, cancellationToken) => await RunAsync(
            result.GetValue(organization)!, result.GetValue(project)!, result.GetValue(repository)!,
            result.GetValue(branch)!, result.GetValue(webhook)!, result.GetValue(username)!, result.GetValue(pool)!, result.GetValue(buildsUrl)!, cancellationToken));

        return command;
    }

    private static async Task<int> RunAsync(string organization, string project, string repository, string branch, string webhook, string username, string pool, string buildsUrl, CancellationToken cancellationToken)
    {
        var pat = Environment.GetEnvironmentVariable("ADO_PAT");
        var password = Environment.GetEnvironmentVariable("AIFACTORY_WEBHOOK_PASSWORD");

        if (string.IsNullOrWhiteSpace(pat) || string.IsNullOrWhiteSpace(password))
        {
            Console.Error.WriteLine("Set ADO_PAT and AIFACTORY_WEBHOOK_PASSWORD in the environment before setup.");

            return 1;
        }

        if (!Uri.TryCreate(webhook, UriKind.Absolute, out var hookUri) || hookUri.Scheme != Uri.UriSchemeHttps ||
            !string.IsNullOrEmpty(hookUri.UserInfo) || !string.IsNullOrEmpty(hookUri.Query) || !string.IsNullOrEmpty(hookUri.Fragment) ||
            new[] { organization, project, repository, branch, username, pool }.Any(string.IsNullOrWhiteSpace) ||
            new[] { organization, project, repository, branch, username, pool }.Any(s => s.Contains('\n') || s.Contains('\r')) ||
            username.Contains(':') || !Uri.TryCreate(buildsUrl, UriKind.Absolute, out var buildsUri) || buildsUri.Scheme != Uri.UriSchemeHttps ||
            !string.IsNullOrEmpty(buildsUri.UserInfo) || !string.IsNullOrEmpty(buildsUri.Query) || !string.IsNullOrEmpty(buildsUri.Fragment) || buildsUrl.Contains('\n') || buildsUrl.Contains('\r'))
        {
            Console.Error.WriteLine("Supply valid values and an HTTPS webhook URL without credentials, query or fragment.");

            return 1;
        }

        try
        {
            using var client = new HttpClient
            {
                BaseAddress = new Uri($"https://dev.azure.com/{Uri.EscapeDataString(organization)}/"),
                Timeout = TimeSpan.FromSeconds(60)
            };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($":{pat}")));
            var projectPath = Uri.EscapeDataString(project);
            var projectJson = await GetJsonAsync(client, $"_apis/projects/{projectPath}?api-version=7.1", cancellationToken);
            var projectId = projectJson.GetProperty("id").GetString()!;
            var repoJson = await GetJsonAsync(client, $"{projectPath}/_apis/git/repositories/{Uri.EscapeDataString(repository)}?api-version=7.1", cancellationToken);
            var repoId = repoJson.GetProperty("id").GetString()!;
            var repoName = repoJson.GetProperty("name").GetString()!;
            var branchName = branch.StartsWith("refs/heads/", StringComparison.Ordinal) ? branch[11..] : branch;
            var repoPath = $"{projectPath}/_apis/git/repositories/{Uri.EscapeDataString(repoId)}";
            var refs = await GetJsonAsync(client, $"{repoPath}/refs?filter={Uri.EscapeDataString("heads/" + branchName)}&api-version=7.1", cancellationToken);
            var refName = "refs/heads/" + branchName;
            var match = refs.GetProperty("value").EnumerateArray().FirstOrDefault(x => x.GetProperty("name").GetString() == refName);

            if (match.ValueKind == JsonValueKind.Undefined)
            {
                throw new InvalidOperationException("The specified repository branch does not exist.");
            }

            const string yamlPath = "/.aifactory/investigate.yml";
            var yaml = PipelineYaml(organization, project, pool, buildsUrl.TrimEnd('/'), repoName, branchName);
            await UpdatePipelineYamlAsync(client, repoPath, branchName, refName, match.GetProperty("objectId").GetString()!, yamlPath, yaml, cancellationToken);

            const string pipelineName = "AI Factory Investigation";
            var pipelines = await GetJsonAsync(client, $"{projectPath}/_apis/pipelines?api-version=7.1", cancellationToken);
            var existing = pipelines.GetProperty("value").EnumerateArray().Where(p => p.GetProperty("name").GetString() == pipelineName).ToArray();

            if (existing.Length > 1)
            {
                throw new InvalidOperationException("Multiple AI Factory Investigation pipelines exist; resolve the ambiguity before setup.");
            }

            int pipelineId;

            if (existing.Length == 0)
            {
                var created = await SendJsonAsync(client, HttpMethod.Post, $"{projectPath}/_apis/pipelines?api-version=7.1", new
                {
                    name = pipelineName,
                    configuration = new
                    {
                        type = "yaml",
                        path = yamlPath,
                        repository = new
                        {
                            id = repoId,
                            name = repoName,
                            type = "azureReposGit"
                        }
                    }
                }, cancellationToken);
                pipelineId = created.GetProperty("id").GetInt32();
            }
            else
            {
                pipelineId = existing[0].GetProperty("id").GetInt32();
                var detail = await GetJsonAsync(client, $"{projectPath}/_apis/pipelines/{pipelineId}?api-version=7.1", cancellationToken);
                var config = detail.GetProperty("configuration");

                if (!config.TryGetProperty("path", out var path) || path.GetString() != yamlPath ||
                    !config.TryGetProperty("repository", out var configuredRepo) || !configuredRepo.TryGetProperty("id", out var configuredId) ||
                    !string.Equals(configuredId.GetString(), repoId, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("The existing AI Factory pipeline points at another repository or YAML path; resolve this before setup.");
                }
            }

            // Pipelines created through the API default to the repository's default branch.
            // Update the build definition so queued runs use the branch requested during setup.
            var definitionPath = $"{projectPath}/_apis/build/definitions/{pipelineId}?api-version=7.1";
            var definition = JsonNode.Parse((await GetJsonAsync(client, definitionPath, cancellationToken)).GetRawText())!.AsObject();
            var definitionRepository = definition["repository"]?.AsObject() ?? throw new InvalidOperationException("The pipeline definition has no repository.");

            if (!string.Equals((string?)definitionRepository["defaultBranch"], refName, StringComparison.Ordinal))
            {
                definitionRepository["defaultBranch"] = refName;
                await SendJsonAsync(client, HttpMethod.Put, definitionPath, definition, cancellationToken);
            }

            // The Function must be configured with the printed pipeline ID before it receives events.
            Console.WriteLine($"Pipeline ID: {pipelineId}; project ID: {projectId}.");
            var subscriptions = await GetJsonAsync(client, "_apis/hooks/subscriptions?publisherId=tfs&eventType=workitem.updated&consumerId=webHooks&api-version=7.1", cancellationToken);
            var candidates = subscriptions.GetProperty("value").EnumerateArray().Where(x =>
                x.TryGetProperty("publisherInputs", out var publisher) && publisher.TryGetProperty("projectId", out var p) && string.Equals(p.GetString(), projectId, StringComparison.OrdinalIgnoreCase) &&
                x.TryGetProperty("consumerInputs", out var consumer) && consumer.TryGetProperty("url", out var u) && string.Equals(u.GetString(), webhook, StringComparison.OrdinalIgnoreCase)).ToArray();

            if (candidates.Length > 1)
            {
                throw new InvalidOperationException("Multiple matching webhook subscriptions exist; remove duplicates before setup.");
            }

            var subscription = new
            {
                publisherId = "tfs",
                eventType = "workitem.updated",
                resourceVersion = "1.0",
                consumerId = "webHooks",
                consumerActionId = "httpRequest",
                publisherInputs = new
                {
                    projectId
                },
                consumerInputs = new
                {
                    url = webhook,
                    basicAuthUsername = username,
                    basicAuthPassword = password
                }
            };
            var subscriptionPath = candidates.Length == 0 ? "_apis/hooks/subscriptions?api-version=7.1" : $"_apis/hooks/subscriptions/{candidates[0].GetProperty("id").GetString()}?api-version=7.1";
            await SendJsonAsync(client, candidates.Length == 0 ? HttpMethod.Post : HttpMethod.Put, subscriptionPath, subscription, cancellationToken);
            Console.WriteLine("Setup complete. Configure the Function and the pipeline secret variables before adding the trigger tag.");

            return 0;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException or TaskCanceledException)
        {
            Console.Error.WriteLine($"Setup failed: {ex.Message}");

            return 1;
        }
    }

    internal static async Task UpdatePipelineYamlAsync(HttpClient client, string repoPath, string branchName, string refName, string oldObjectId, string yamlPath, string yaml, CancellationToken cancellationToken)
    {
        var itemUrl = $"{repoPath}/items?path={Uri.EscapeDataString(yamlPath)}&versionDescriptor.version={Uri.EscapeDataString(branchName)}&versionDescriptor.versionType=branch&$format=text&api-version=7.1";
        using var currentResponse = await client.GetAsync(itemUrl, cancellationToken);
        string? current = null;

        if (currentResponse.IsSuccessStatusCode)
        {
            current = await currentResponse.Content.ReadAsStringAsync(cancellationToken);

            if (!current.StartsWith("# Managed by AI Factory", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"{yamlPath} already exists and is not managed by AI Factory.");
            }
        }
        else if (currentResponse.StatusCode != HttpStatusCode.NotFound)
        {
            currentResponse.EnsureSuccessStatusCode();
        }

        if (!string.Equals(current?.Replace("\r\n", "\n"), yaml.Replace("\r\n", "\n"), StringComparison.Ordinal))
        {
            var push = new
            {
                refUpdates = new[]
                {
                    new
                    {
                        name = refName,
                        oldObjectId = oldObjectId
                    }
                },
                commits = new[]
                {
                    new
                    {
                        comment = "Configure AI Factory investigation pipeline",
                        changes = new[]
                        {
                            new
                            {
                                changeType = current is null ? "add" : "edit",
                                item = new
                                {
                                    path = yamlPath
                                },
                                newContent = new
                                {
                                    content = yaml,
                                    contentType = "rawtext"
                                }
                            }
                        }
                    }
                }
            };
            await SendJsonAsync(client, HttpMethod.Post, $"{repoPath}/pushes?api-version=7.1", push, cancellationToken);
            Console.WriteLine($"Committed {yamlPath} to {refName}.");
        }

        else
        {
            Console.WriteLine($"{yamlPath} is already up to date on {refName}.");
        }
    }

    internal static string PipelineYaml(string organization, string project, string pool, string buildsUrl, string repository, string branch)
    {
        using var stream = typeof(SetupCommand).Assembly.GetManifestResourceStream("CLI.investigate.yml")
            ?? throw new InvalidOperationException("The investigation pipeline template is missing.");
        using var reader = new StreamReader(stream);
        var values = new Dictionary<string, string>
        {
            ["__POOL__"] = YamlQuote(pool),
            ["__ORGANIZATION__"] = YamlQuote(organization),
            ["__PROJECT__"] = YamlQuote(project),
            ["__BUILDS_URL__"] = YamlQuote(buildsUrl),
            ["__REPOSITORY__"] = YamlQuote(repository),
            ["__REPOSITORY_URL__"] = YamlQuote($"https://dev.azure.com/{Uri.EscapeDataString(organization)}/{Uri.EscapeDataString(project)}/_git/{Uri.EscapeDataString(repository)}"),
            ["__BRANCH__"] = YamlQuote(branch)
        };

        return System.Text.RegularExpressions.Regex.Replace(reader.ReadToEnd(), "__POOL__|__ORGANIZATION__|__PROJECT__|__BUILDS_URL__|__REPOSITORY__|__REPOSITORY_URL__|__BRANCH__", match => values[match.Value]);
    }

    private static string YamlQuote(string value) => value.Replace("'", "''", StringComparison.Ordinal);

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string url, CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellationToken);
    }

    private static async Task<JsonElement> SendJsonAsync(HttpClient client, HttpMethod method, string url, object body, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, url)
        {
            Content = JsonContent.Create(body)
        };
        using var response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellationToken);
    }
}
