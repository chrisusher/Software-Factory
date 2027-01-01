using System.CommandLine;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Shared.Agents;
using Shared.Enums;

namespace CLI;

internal static class FactoryAgentsCommand
{
    public static Command Create(HttpMessageHandler? handler)
    {
        var syncFactoryId = new Argument<string>("factory-id");
        var dataDirectory = new Option<string>("--data-dir")
        {
            Description = "Directory containing one folder per source-controlled agent.",
            DefaultValueFactory = _ => Directory.Exists("Data") ? "Data" : Path.Combine(AppContext.BaseDirectory, "Data")
        };
        var sync = new Command("sync", "Upload source-controlled agents and add missing Factory roster entries")
        {
            syncFactoryId,
            dataDirectory
        };
        sync.SetAction(async (result, token) => await SyncAsync(
            result.GetValue(syncFactoryId)!, result.GetValue(dataDirectory)!, handler, token));

        var createFactoryId = new Argument<string>("factory-id");
        var createName = new Option<string>("--name")
        {
            Required = true
        };
        var create = new Command("create", "Create an agent for a factory")
        {
            createFactoryId,
            createName
        };
        create.SetAction(async (result, token) => await SendAsync(CliRequestOperation.Create,
            result.GetValue(createFactoryId)!, null,
            new Agent
            {
                FactoryId = result.GetValue(createFactoryId)!,
                Name = result.GetValue(createName)!
            }, handler, token));

        var listFactoryId = new Argument<string>("factory-id");
        var list = new Command("list", "List agents for a factory")
        {
            listFactoryId
        };
        list.SetAction(async (result, token) => await SendAsync(CliRequestOperation.List, result.GetValue(listFactoryId)!, null, null, handler, token));

        var getFactoryId = new Argument<string>("factory-id");
        var getId = new Argument<string>("id");
        var get = new Command("get", "Read a factory agent")
        {
            getFactoryId,
            getId
        };
        get.SetAction(async (result, token) => await SendAsync(CliRequestOperation.Read,
            result.GetValue(getFactoryId)!, result.GetValue(getId)!, null, handler, token));

        var updateFactoryId = new Option<string>("--factory-id")
        {
            Required = true
        };
        var updateId = new Argument<string>("id");
        var updateName = new Option<string>("--name")
        {
            Required = true
        };
        var update = new Command("update", "Update a factory agent")
        {
            updateId,
            updateFactoryId,
            updateName
        };
        update.SetAction(async (result, token) => await SendAsync(CliRequestOperation.Update,
            result.GetValue(updateFactoryId)!, result.GetValue(updateId)!,
            new Agent
            {
                Id = result.GetValue(updateId)!,
                FactoryId = result.GetValue(updateFactoryId)!,
                Name = result.GetValue(updateName)!
            }, handler, token));

        var deleteFactoryId = new Argument<string>("factory-id");
        var deleteId = new Argument<string>("id");
        var delete = new Command("delete", "Delete a factory agent")
        {
            deleteFactoryId,
            deleteId
        };
        delete.SetAction(async (result, token) => await SendAsync(CliRequestOperation.Delete,
            result.GetValue(deleteFactoryId)!, result.GetValue(deleteId)!, null, handler, token));

        return new Command("factory-agents", "Manage agents belonging to factories")
        {
            sync,
            create,
            list,
            get,
            update,
            delete
        };
    }

    private static async Task<int> SyncAsync(string factoryId, string dataDirectory, HttpMessageHandler? handler, CancellationToken cancellationToken)
    {
        AgentDefinition[] definitions;

        try
        {
            var agentDirectories = Directory.GetDirectories(dataDirectory).Order(StringComparer.Ordinal).ToArray();

            if (agentDirectories.Length == 0)
            {
                Console.Error.WriteLine($"No agent Markdown files were found in '{dataDirectory}'.");

                return 1;
            }

            definitions = agentDirectories.Select(directory => LoadDefinition(directory)).ToArray();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or FormatException or JsonException)
        {
            Console.Error.WriteLine($"Cannot load agent definitions from '{dataDirectory}': {exception.Message}");

            return 1;
        }

        if (definitions.Select(definition => definition.Id).Distinct(StringComparer.Ordinal).Count() != definitions.Length)
        {
            Console.Error.WriteLine("Agent Markdown files must have unique IDs.");

            return 1;
        }

        var apiUrl = Environment.GetEnvironmentVariable("AIFACTORY_API_URL") ?? "http://localhost:7071/";

        if (!Uri.TryCreate(apiUrl, UriKind.Absolute, out var api) ||
            !(api.Scheme == Uri.UriSchemeHttps || (api.Scheme == Uri.UriSchemeHttp && api.IsLoopback)) ||
            !string.IsNullOrEmpty(api.UserInfo) || !string.IsNullOrEmpty(api.Query) || !string.IsNullOrEmpty(api.Fragment))
        {
            Console.Error.WriteLine("AIFACTORY_API_URL must be an absolute HTTPS URL (HTTP is allowed for localhost).");

            return 1;
        }

        var syncDefinitionKey = Environment.GetEnvironmentVariable("AIFACTORY_SYNC_AGENT_KEY");
        var listDefinitionsKey = Environment.GetEnvironmentVariable("AIFACTORY_LIST_AGENTS_KEY");
        var listFactoryAgentsKey = Environment.GetEnvironmentVariable("AIFACTORY_LIST_FACTORY_AGENT_KEY");
        var createFactoryAgentKey = Environment.GetEnvironmentVariable("AIFACTORY_CREATE_FACTORY_AGENT_KEY");

        if (string.IsNullOrWhiteSpace(syncDefinitionKey) || string.IsNullOrWhiteSpace(listDefinitionsKey) ||
            string.IsNullOrWhiteSpace(listFactoryAgentsKey) || string.IsNullOrWhiteSpace(createFactoryAgentKey))
        {
            Console.Error.WriteLine("Set AIFACTORY_SYNC_AGENT_KEY, AIFACTORY_LIST_AGENTS_KEY, AIFACTORY_LIST_FACTORY_AGENT_KEY, and AIFACTORY_CREATE_FACTORY_AGENT_KEY to sync agents.");

            return 1;
        }

        try
        {
            using var client = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
            client.BaseAddress = new Uri(api.AbsoluteUri.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(30);

            using var definitionsRequest = new HttpRequestMessage(HttpMethod.Get, "api/agents");
            definitionsRequest.Headers.Add("x-functions-key", listDefinitionsKey);
            using var definitionsResponse = await client.SendAsync(definitionsRequest, cancellationToken);

            if (!definitionsResponse.IsSuccessStatusCode)
            {
                Console.Error.WriteLine($"Could not read the agent registry (HTTP {(int)definitionsResponse.StatusCode}).");

                return 1;
            }

            var existingDefinitions = await definitionsResponse.Content.ReadFromJsonAsync<AgentDefinition[]>(cancellationToken: cancellationToken)
                ?? throw new JsonException("The agent registry returned an empty response.");

            if (!TryOrderDefinitions(definitions, existingDefinitions, out var orderedDefinitions, out var dependencyError))
            {
                Console.Error.WriteLine(dependencyError);

                return 1;
            }

            foreach (var definition in orderedDefinitions)
            {
                using var request = new HttpRequestMessage(HttpMethod.Put, $"api/agents/{Uri.EscapeDataString(definition.Id)}")
                {
                    Content = JsonContent.Create(definition)
                };
                request.Headers.Add("x-functions-key", syncDefinitionKey);
                using var response = await client.SendAsync(request, cancellationToken);

                if (!response.IsSuccessStatusCode)
                {
                    Console.Error.WriteLine($"Could not upload agent '{definition.Id}' (HTTP {(int)response.StatusCode}).");

                    return 1;
                }
            }

            var rosterPath = $"api/factories/{Uri.EscapeDataString(factoryId)}/agents";
            using var listRequest = new HttpRequestMessage(HttpMethod.Get, rosterPath);
            listRequest.Headers.Add("x-functions-key", listFactoryAgentsKey);
            using var listResponse = await client.SendAsync(listRequest, cancellationToken);

            if (!listResponse.IsSuccessStatusCode)
            {
                Console.Error.WriteLine($"Could not read Factory '{factoryId}' roster (HTTP {(int)listResponse.StatusCode}).");

                return 1;
            }

            var roster = await listResponse.Content.ReadFromJsonAsync<Agent[]>(cancellationToken: cancellationToken)
                ?? throw new JsonException("The Factory agent API returned an empty response.");
            var existingDefinitionIds = roster.Where(agent => agent.DefinitionId is not null)
                .Select(agent => agent.DefinitionId!)
                .ToHashSet(StringComparer.Ordinal);

            foreach (var definition in definitions.Where(definition => !existingDefinitionIds.Contains(definition.Id)))
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, rosterPath)
                {
                    Content = JsonContent.Create(new Agent
                    {
                        FactoryId = factoryId,
                        DefinitionId = definition.Id,
                        Name = definition.Name
                    })
                };
                request.Headers.Add("x-functions-key", createFactoryAgentKey);
                using var response = await client.SendAsync(request, cancellationToken);

                if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.Conflict)
                {
                    Console.Error.WriteLine($"Could not add agent '{definition.Id}' to Factory '{factoryId}' (HTTP {(int)response.StatusCode}).");

                    return 1;
                }
            }

            Console.WriteLine($"Synced {definitions.Length} agent definitions and Factory '{factoryId}' roster entries.");

            return 0;
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or JsonException or TaskCanceledException or FormatException)
        {
            Console.Error.WriteLine($"Agent sync failed: {exception.Message}");

            return 1;
        }
    }

    private static AgentDefinition LoadDefinition(string agentDirectory)
    {
        var definitionPath = Path.Combine(agentDirectory, "AGENT.md");

        if (!File.Exists(definitionPath))
        {
            throw new FormatException($"Agent directory '{agentDirectory}' does not contain AGENT.md.");
        }

        var definition = AgentDefinitionMarkdown.Parse(File.ReadAllText(definitionPath));
        var folderName = Path.GetFileName(agentDirectory);

        if (!string.Equals(folderName, definition.Id, StringComparison.Ordinal))
        {
            throw new FormatException($"Agent directory '{folderName}' must match the AGENT.md ID '{definition.Id}'.");
        }

        var resources = Directory.GetFiles(agentDirectory, "*", SearchOption.AllDirectories)
            .Where(path => !string.Equals(path, definitionPath, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(path => new AgentDefinitionResource
            {
                Path = Path.GetRelativePath(agentDirectory, path).Replace(Path.DirectorySeparatorChar, '/'),
                ContentBase64 = Convert.ToBase64String(File.ReadAllBytes(path))
            })
            .ToArray();

        return new AgentDefinition
        {
            Id = definition.Id,
            Name = definition.Name,
            Description = definition.Description,
            Instructions = definition.Instructions,
            WorkspaceAccessMode = definition.WorkspaceAccessMode,
            AllowedHandoffTargets = definition.AllowedHandoffTargets,
            Resources = resources
        };
    }

    private static bool TryOrderDefinitions(AgentDefinition[] definitions, AgentDefinition[] existingDefinitions,
        out AgentDefinition[] orderedDefinitions, out string? error)
    {
        var sourceIds = definitions.Select(definition => definition.Id).ToHashSet(StringComparer.Ordinal);
        var existingIds = existingDefinitions.Select(definition => definition.Id).ToHashSet(StringComparer.Ordinal);
        var missingTargets = definitions.SelectMany(definition => definition.AllowedHandoffTargets)
            .Where(target => !sourceIds.Contains(target) && !existingIds.Contains(target))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        if (missingTargets.Length > 0)
        {
            orderedDefinitions = [];
            error = $"Unresolved agent handoff targets: {string.Join(", ", missingTargets)}.";

            return false;
        }

        var pendingIds = new HashSet<string>(sourceIds, StringComparer.Ordinal);
        var ordered = new List<AgentDefinition>(definitions.Length);

        while (pendingIds.Count > 0)
        {
            var ready = definitions.Where(definition => pendingIds.Contains(definition.Id) &&
                    definition.AllowedHandoffTargets.All(target => !pendingIds.Contains(target)))
                .OrderBy(definition => definition.Id, StringComparer.Ordinal)
                .ToArray();

            if (ready.Length == 0)
            {
                orderedDefinitions = [];
                error = $"Agent handoff dependency cycle detected among: {string.Join(", ", pendingIds.Order(StringComparer.Ordinal))}.";

                return false;
            }

            ordered.AddRange(ready);

            foreach (var definition in ready)
            {
                pendingIds.Remove(definition.Id);
            }
        }

        orderedDefinitions = ordered.ToArray();
        error = null;

        return true;
    }

    private static async Task<int> SendAsync(CliRequestOperation operation, string factoryId, string? id,
        Agent? agent, HttpMessageHandler? handler, CancellationToken cancellationToken)
    {
        var keyName = operation.GetFunctionKeyName(CliRequestResource.FactoryAgent);
        var method = operation.GetHttpMethod();
        var key = Environment.GetEnvironmentVariable(keyName);
        var apiUrl = Environment.GetEnvironmentVariable("AIFACTORY_API_URL") ?? "http://localhost:7071/";

        if (!Uri.TryCreate(apiUrl, UriKind.Absolute, out var api) ||
            !(api.Scheme == Uri.UriSchemeHttps || (api.Scheme == Uri.UriSchemeHttp && api.IsLoopback)) ||
            !string.IsNullOrEmpty(api.UserInfo) || !string.IsNullOrEmpty(api.Query) || !string.IsNullOrEmpty(api.Fragment))
        {
            Console.Error.WriteLine("AIFACTORY_API_URL must be an absolute HTTPS URL (HTTP is allowed for localhost).");

            return 1;
        }

        if (string.IsNullOrWhiteSpace(key))
        {
            Console.Error.WriteLine($"Set {keyName} to the function key for this operation.");

            return 1;
        }

        try
        {
            using var client = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
            client.BaseAddress = new Uri(api.AbsoluteUri.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(30);
            var path = $"api/factories/{Uri.EscapeDataString(factoryId)}/agents";

            if (id is not null)
            {
                path += $"/{Uri.EscapeDataString(id)}";
            }

            using var request = new HttpRequestMessage(method, path);
            request.Headers.Add("x-functions-key", key);

            if (agent is not null)
            {
                request.Content = JsonContent.Create(agent);
            }

            using var response = await client.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                Console.Error.WriteLine(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                    ? $"Factory agent access denied. Check {keyName}."
                    : $"Factory agent request failed (HTTP {(int)response.StatusCode}).");

                return 1;
            }

            if (response.StatusCode == HttpStatusCode.NoContent)
            {
                Console.WriteLine($"Deleted factory agent '{id}'.");
            }
            else if (method == HttpMethod.Get)
            {
                using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));

                if (document.RootElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in document.RootElement.EnumerateArray())
                        Print(item);
                }
                else
                    Print(document.RootElement);
            }
            else if (method == HttpMethod.Post)
            {
                using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
                Console.WriteLine($"Created factory agent '{document.RootElement.GetProperty("id").GetString()}'.");
            }
            else
            {
                Console.WriteLine($"Updated factory agent '{agent!.Id}'.");
            }

            return 0;
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or JsonException or TaskCanceledException or FormatException)
        {
            Console.Error.WriteLine($"Factory agent request failed: {exception.Message}");

            return 1;
        }
    }

    private static void Print(JsonElement agent) =>
        Console.WriteLine($"{agent.GetProperty("id").GetString()}\t{agent.GetProperty("factoryId").GetString()}\t{agent.GetProperty("name").GetString()}");
}
