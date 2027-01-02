using System.CommandLine;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Shared.Enums;
using Shared.Projects;

namespace CLI;

internal static class ProjectMemoriesCommand
{
    public static Command Create(HttpMessageHandler? handler)
    {
        var createProjectId = new Argument<string>("project-id");
        var description = new Option<string>("--description")
        {
            Required = true
        };
        var categories = new Option<string[]>("--category")
        {
            Required = true,
            Description = "Memory category; repeat for multiple categories."
        };
        var markdownFile = new Option<string>("--markdown-file")
        {
            Required = true,
            Description = "Path to a UTF-8 Markdown file."
        };
        var create = new Command("create", "Create a memory for a project")
        {
            createProjectId,
            description,
            categories,
            markdownFile
        };
        create.SetAction(async (result, cancellationToken) => await CreateAsync(
            result.GetValue(createProjectId)!,
            result.GetValue(description)!,
            result.GetValue(categories) ?? [],
            result.GetValue(markdownFile)!,
            handler,
            cancellationToken));

        var listProjectId = new Argument<string>("project-id");
        var list = new Command("list", "List memories for a project")
        {
            listProjectId
        };
        list.SetAction(async (result, cancellationToken) => await SendAsync(
            CliRequestOperation.List,
            result.GetValue(listProjectId)!,
            null,
            null,
            handler,
            cancellationToken));

        var getProjectId = new Argument<string>("project-id");
        var memoryId = new Argument<string>("memory-id");
        var get = new Command("get", "Get a project memory and its Markdown")
        {
            getProjectId,
            memoryId
        };
        get.SetAction(async (result, cancellationToken) => await SendAsync(
            CliRequestOperation.Read,
            result.GetValue(getProjectId)!,
            result.GetValue(memoryId)!,
            null,
            handler,
            cancellationToken));

        return new Command("memories", "Manage project memories")
        {
            create,
            list,
            get
        };
    }

    private static async Task<int> CreateAsync(
        string projectId,
        string description,
        string[] categories,
        string markdownFile,
        HttpMessageHandler? handler,
        CancellationToken cancellationToken)
    {
        string markdown;

        try
        {
            markdown = await File.ReadAllTextAsync(markdownFile, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Console.Error.WriteLine($"Cannot read Markdown file '{markdownFile}': {exception.Message}");

            return 1;
        }

        return await SendAsync(
            CliRequestOperation.Create,
            projectId,
            null,
            new MemoryCreateRequest(categories, description, markdown),
            handler,
            cancellationToken);
    }

    private static async Task<int> SendAsync(
        CliRequestOperation operation,
        string projectId,
        string? memoryId,
        MemoryCreateRequest? createRequest,
        HttpMessageHandler? handler,
        CancellationToken cancellationToken)
    {
        var keyName = operation.GetFunctionKeyName(CliRequestResource.Memory);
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
            var path = $"api/projects/{Uri.EscapeDataString(projectId)}/memories";

            if (memoryId is not null)
            {
                path += $"/{Uri.EscapeDataString(memoryId)}";
            }

            using var request = new HttpRequestMessage(operation.GetHttpMethod(), path);
            request.Headers.Add("x-functions-key", key);

            if (createRequest is not null)
            {
                request.Content = JsonContent.Create(createRequest);
            }

            using var response = await client.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                Console.Error.WriteLine(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                    ? $"Memory access denied. Check {keyName}."
                    : $"Memory request failed (HTTP {(int)response.StatusCode}).");

                return 1;
            }

            if (operation == CliRequestOperation.Create)
            {
                var memory = await response.Content.ReadFromJsonAsync<ProjectMemory>(cancellationToken: cancellationToken)
                    ?? throw new JsonException("The API returned an empty memory.");
                Console.WriteLine($"Created memory '{memory.Id}'.");
            }
            else if (operation == CliRequestOperation.List)
            {
                var memories = await response.Content.ReadFromJsonAsync<ProjectMemory[]>(cancellationToken: cancellationToken)
                    ?? throw new JsonException("The API returned an empty memory list.");

                foreach (var memory in memories)
                {
                    Console.WriteLine($"{memory.Id}\t{memory.CreatedAt:O}\t{string.Join(',', memory.Categories)}\t{memory.Description}");
                }
            }
            else
            {
                var memory = await response.Content.ReadFromJsonAsync<ProjectMemory>(cancellationToken: cancellationToken)
                    ?? throw new JsonException("The API returned an empty memory.");
                Console.WriteLine($"Id: {memory.Id}");
                Console.WriteLine($"Project: {memory.ProjectId}");
                Console.WriteLine($"Created: {memory.CreatedAt:O}");
                Console.WriteLine($"Categories: {string.Join(", ", memory.Categories)}");
                Console.WriteLine($"Description: {memory.Description}");
                Console.WriteLine();
                Console.Write(memory.Markdown);
            }

            return 0;
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or JsonException or TaskCanceledException or FormatException)
        {
            Console.Error.WriteLine($"Memory request failed: {exception.Message}");

            return 1;
        }
    }

    private sealed record MemoryCreateRequest(string[] Categories, string Description, string Markdown);
}
