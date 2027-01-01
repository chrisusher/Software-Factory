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
        var createFactoryId = new Argument<string>("factory-id");
        var createName = new Option<string>("--name")
        {
            Required = true
        };
        var createKind = new Option<string>("--kind")
        {
            Description = "Agent kind: custom, cosmos, or blob-storage (default: custom)."
        };
        createKind.AcceptOnlyFromAmong("custom", "cosmos", "blob-storage");
        var create = new Command("create", "Create an agent for a factory")
        {
            createFactoryId,
            createName,
            createKind
        };
        create.SetAction(async (result, token) => await SendAsync(CliRequestOperation.Create,
            result.GetValue(createFactoryId)!, null,
            new Agent
            {
                FactoryId = result.GetValue(createFactoryId)!,
                Name = result.GetValue(createName)!,
                Kind = ParseKind(result.GetValue(createKind))
            }, handler, token));

        var listProjectId = new Argument<string>("project-id");
        var listFactoryId = new Argument<string>("factory-id");
        var list = new Command("list", "List agents for a factory")
        {
            listProjectId,
            listFactoryId
        };
        list.SetAction(async (result, token) => await SendAsync(CliRequestOperation.List, result.GetValue(listFactoryId)!, null, null, handler, token,
            result.GetValue(listProjectId)!));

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
            create,
            list,
            get,
            update,
            delete
        };
    }

    private static async Task<int> SendAsync(CliRequestOperation operation, string factoryId, string? id,
        Agent? agent, HttpMessageHandler? handler, CancellationToken cancellationToken, string? projectId = null)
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
            var path = operation == CliRequestOperation.List
                ? $"api/projects/{Uri.EscapeDataString(projectId!)}/factories/{Uri.EscapeDataString(factoryId)}/agents"
                : $"api/factories/{Uri.EscapeDataString(factoryId)}/agents";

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

    private static AgentKind ParseKind(string? kind) => kind switch
    {
        "cosmos" => AgentKind.Cosmos,
        "blob-storage" => AgentKind.BlobStorage,
        _ => AgentKind.Custom
    };

    private static void Print(JsonElement agent) =>
        Console.WriteLine($"{agent.GetProperty("id").GetString()}\t{agent.GetProperty("factoryId").GetString()}\t{agent.GetProperty("kind").GetString()}\t{agent.GetProperty("name").GetString()}");
}
