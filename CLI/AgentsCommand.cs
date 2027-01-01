using System.CommandLine;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Shared.Agents;

namespace CLI;

internal static class AgentsCommand
{
    private const string CreateKey = "AIFACTORY_CREATE_AGENT_KEY";
    private const string ListKey = "AIFACTORY_LIST_AGENTS_KEY";

    public static Command Create(HttpMessageHandler? handler)
    {
        var name = new Option<string>("--name")
        {
            Required = true
        };
        var description = new Option<string>("--description")
        {
            Required = true
        };
        var instructions = new Option<string>("--instructions-file")
        {
            Required = true
        };
        var access = new Option<string>("--access")
        {
            Required = true
        };
        access.AcceptOnlyFromAmong(AgentDefinition.ReadOnly, AgentDefinition.WorkspaceWrite);
        var handoff = new Option<string[]>("--handoff-to")
        {
            Description = "Allowed handoff target; repeat for multiple targets."
        };
        var create = new Command("create", "Create an agent from an instructions file")
        {
            name,
            description,
            instructions,
            access,
            handoff
        };
        create.SetAction(async (result, cancellationToken) => await CreateAsync(
            result.GetValue(name)!, result.GetValue(description)!, result.GetValue(instructions)!,
            result.GetValue(access)!, result.GetValue(handoff) ?? [], handler, cancellationToken));

        var list = new Command("list", "List registered agents");
        list.SetAction(async (result, cancellationToken) => await SendAsync(null, handler, cancellationToken));

        return new Command("agents", "Manage reusable agents")
        {
            create,
            list
        };
    }

    private static async Task<int> CreateAsync(string name, string description, string path, string access, string[] handoff, HttpMessageHandler? handler, CancellationToken cancellationToken)
    {
        string instructions;

        try
        {
            instructions = await File.ReadAllTextAsync(path, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Console.Error.WriteLine($"Cannot read instructions file '{path}': {ex.Message}");

            return 1;
        }

        var definition = new AgentDefinition
        {
            Name = name,
            Description = description,
            Instructions = instructions,
            WorkspaceAccessMode = access,
            AllowedHandoffTargets = handoff
        };

        return await SendAsync(definition, handler, cancellationToken);
    }

    private static async Task<int> SendAsync(AgentDefinition? definition, HttpMessageHandler? handler, CancellationToken cancellationToken)
    {
        var keyName = definition is null ? ListKey : CreateKey;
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
            using var request = new HttpRequestMessage(definition is null ? HttpMethod.Get : HttpMethod.Post, "api/agents");
            request.Headers.Add("x-functions-key", key);

            if (definition is not null)
            {
                request.Content = JsonContent.Create(definition);
            }

            using var response = await client.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    Console.Error.WriteLine($"Registry access denied. Check {keyName} and its permission for this operation.");
                }
                else if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict)
                {
                    var error = await response.Content.ReadFromJsonAsync<RegistryError>(cancellationToken: cancellationToken);
                    Console.Error.WriteLine(error?.Error ?? $"Registry rejected the request (HTTP {(int)response.StatusCode}).");
                }
                else
                {
                    Console.Error.WriteLine($"Registry request failed (HTTP {(int)response.StatusCode}).");
                }

                return 1;
            }

            if (definition is null)
            {
                var agents = await response.Content.ReadFromJsonAsync<AgentDefinition[]>(cancellationToken: cancellationToken)
                    ?? throw new JsonException("The registry returned an empty response.");

                foreach (var agent in agents)
                {
                    Console.WriteLine($"{agent.Id}\t{agent.WorkspaceAccessMode}\t{agent.Description}");
                }
            }
            else
            {
                var created = await response.Content.ReadFromJsonAsync<AgentDefinition>(cancellationToken: cancellationToken)
                    ?? throw new JsonException("The registry returned an empty response.");
                Console.WriteLine($"Created agent '{created.Id}'.");
            }

            return 0;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or TaskCanceledException or FormatException)
        {
            Console.Error.WriteLine($"Registry request failed: {ex.Message}");

            return 1;
        }
    }

    private sealed record RegistryError(string? Error);
}
