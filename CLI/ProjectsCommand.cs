using System.CommandLine;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Shared.Projects;

namespace CLI;

internal static class ProjectsCommand
{
    public static Command Create(HttpMessageHandler? handler)
    {
        var createOrganisationId = new Option<string>("--organisation-id")
        {
            Required = true
        };
        var createName = new Option<string>("--azure-devops-project-name")
        {
            Required = true
        };
        var create = new Command("create", "Create an Azure DevOps project")
        {
            createOrganisationId,
            createName
        };
        create.SetAction(async (result, token) => await SendAsync("Create", HttpMethod.Post, null, null, new Project
        {
            OrganisationId = result.GetValue(createOrganisationId)!,
            AzureDevOpsProjectName = result.GetValue(createName)!
        }, handler, token));

        var list = new Command("list", "List Azure DevOps projects");
        list.SetAction(async (_, token) => await SendAsync("List", HttpMethod.Get, null, null, null, handler, token));

        var getOrganisationId = new Argument<string>("organisation-id");
        var getId = new Argument<string>("id");
        var get = new Command("get", "Read an Azure DevOps project")
        {
            getOrganisationId,
            getId
        };
        get.SetAction(async (result, token) => await SendAsync("Read", HttpMethod.Get, result.GetValue(getOrganisationId), result.GetValue(getId), null, handler, token));

        var updateId = new Argument<string>("id");
        var updateOrganisationId = new Option<string>("--organisation-id")
        {
            Required = true
        };
        var updateName = new Option<string>("--azure-devops-project-name")
        {
            Required = true
        };
        var update = new Command("update", "Update an Azure DevOps project")
        {
            updateId,
            updateOrganisationId,
            updateName
        };
        update.SetAction(async (result, token) => await SendAsync("Update", HttpMethod.Put, result.GetValue(updateOrganisationId), result.GetValue(updateId), new Project
        {
            Id = result.GetValue(updateId)!,
            OrganisationId = result.GetValue(updateOrganisationId)!,
            AzureDevOpsProjectName = result.GetValue(updateName)!
        }, handler, token));

        var deleteOrganisationId = new Argument<string>("organisation-id");
        var deleteId = new Argument<string>("id");
        var delete = new Command("delete", "Delete an Azure DevOps project")
        {
            deleteOrganisationId,
            deleteId
        };
        delete.SetAction(async (result, token) => await SendAsync("Delete", HttpMethod.Delete, result.GetValue(deleteOrganisationId), result.GetValue(deleteId), null, handler, token));

        return new Command("projects", "Manage Azure DevOps projects")
        {
            create,
            list,
            get,
            update,
            delete
        };
    }

    private static async Task<int> SendAsync(string operation, HttpMethod method, string? organisationId, string? id, Project? project,
        HttpMessageHandler? handler, CancellationToken cancellationToken)
    {
        var keyName = $"AIFACTORY_{operation.ToUpperInvariant()}_PROJECT_KEY";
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
            var path = id is null ? "api/projects" :
                $"api/organisations/{Uri.EscapeDataString(organisationId!)}/projects/{Uri.EscapeDataString(id)}";
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Add("x-functions-key", key);

            if (project is not null)
            {
                request.Content = JsonContent.Create(project);
            }

            using var response = await client.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                Console.Error.WriteLine(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                    ? $"Project access denied. Check {keyName}."
                    : $"Project request failed (HTTP {(int)response.StatusCode}).");

                return 1;
            }

            if (response.StatusCode == HttpStatusCode.NoContent)
            {
                Console.WriteLine($"Deleted project '{id}'.");
            }
            else if (method == HttpMethod.Get)
            {
                using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));

                if (document.RootElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in document.RootElement.EnumerateArray())
                    {
                        Print(item);
                    }
                }
                else
                {
                    Print(document.RootElement);
                }
            }
            else
            {
                if (method == HttpMethod.Post)
                {
                    using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
                    Console.WriteLine($"Created project '{document.RootElement.GetProperty("id").GetString()}'.");
                }
                else
                {
                    Console.WriteLine($"Updated project '{project!.Id}'.");
                }
            }

            return 0;
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or JsonException or TaskCanceledException or FormatException)
        {
            Console.Error.WriteLine($"Project request failed: {exception.Message}");

            return 1;
        }
    }

    private static void Print(JsonElement project) =>
        Console.WriteLine($"{project.GetProperty("id").GetString()}\t{project.GetProperty("organisationId").GetString()}\t{project.GetProperty("azureDevOpsProjectName").GetString()}");
}
