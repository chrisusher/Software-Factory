using System.CommandLine;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Shared.Enums;
using Shared.Repos;

namespace CLI;

internal static class ReposCommand
{
    public static Command Create(HttpMessageHandler? handler)
    {
        var createProjectId = new Argument<string>("project-id");
        var createProvider = new Option<RepoProvider>("--provider")
        {
            Required = true
        };
        var create = new Command("create", "Create a repo for a project")
        {
            createProjectId,
            createProvider
        };
        create.SetAction(async (result, token) => await SendAsync(CliRequestOperation.Create,
            result.GetValue(createProjectId)!, null,
            new Repo
            {
                ProjectId = result.GetValue(createProjectId)!,
                Provider = result.GetValue(createProvider)
            }, handler, token));

        var listProjectId = new Argument<string>("project-id");
        var list = new Command("list", "List repos for a project")
        {
            listProjectId
        };
        list.SetAction(async (result, token) => await SendAsync(CliRequestOperation.List, result.GetValue(listProjectId)!, null, null, handler, token));

        var getProjectId = new Argument<string>("project-id");
        var getId = new Argument<string>("id");
        var get = new Command("get", "Read a repo")
        {
            getProjectId,
            getId
        };
        get.SetAction(async (result, token) => await SendAsync(CliRequestOperation.Read,
            result.GetValue(getProjectId)!, result.GetValue(getId)!, null, handler, token));

        var updateProjectId = new Argument<string>("project-id");
        var updateId = new Argument<string>("id");
        var updateProvider = new Option<RepoProvider>("--provider")
        {
            Required = true
        };
        var update = new Command("update", "Update a repo")
        {
            updateProjectId,
            updateId,
            updateProvider
        };
        update.SetAction(async (result, token) => await SendAsync(CliRequestOperation.Update,
            result.GetValue(updateProjectId)!, result.GetValue(updateId)!,
            new Repo
            {
                Id = result.GetValue(updateId)!,
                ProjectId = result.GetValue(updateProjectId)!,
                Provider = result.GetValue(updateProvider)
            }, handler, token));

        var deleteProjectId = new Argument<string>("project-id");
        var deleteId = new Argument<string>("id");
        var delete = new Command("delete", "Delete a repo")
        {
            deleteProjectId,
            deleteId
        };
        delete.SetAction(async (result, token) => await SendAsync(CliRequestOperation.Delete,
            result.GetValue(deleteProjectId)!, result.GetValue(deleteId)!, null, handler, token));

        return new Command("repos", "Manage project repos")
        {
            create,
            list,
            get,
            update,
            delete
        };
    }

    private static async Task<int> SendAsync(CliRequestOperation operation, string projectId, string? id,
        Repo? repo, HttpMessageHandler? handler, CancellationToken cancellationToken)
    {
        var keyName = operation.GetFunctionKeyName(CliRequestResource.Repo);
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
            var path = $"api/projects/{Uri.EscapeDataString(projectId)}/repos";

            if (id is not null)
            {
                path += $"/{Uri.EscapeDataString(id)}";
            }

            using var request = new HttpRequestMessage(method, path);
            request.Headers.Add("x-functions-key", key);

            if (repo is not null)
            {
                request.Content = method == HttpMethod.Post
                    ? JsonContent.Create(new
                    {
                        repo.ProjectId,
                        repo.Provider
                    })
                    : JsonContent.Create(repo);
            }

            using var response = await client.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                Console.Error.WriteLine(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                    ? $"Repo access denied. Check {keyName}."
                    : $"Repo request failed (HTTP {(int)response.StatusCode}).");

                return 1;
            }

            if (response.StatusCode == HttpStatusCode.NoContent)
            {
                Console.WriteLine($"Deleted repo '{id}'.");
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
            else if (method == HttpMethod.Post)
            {
                using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
                Console.WriteLine($"Created repo '{document.RootElement.GetProperty("id").GetString()}'.");
            }
            else
            {
                Console.WriteLine($"Updated repo '{repo!.Id}'.");
            }

            return 0;
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or JsonException or TaskCanceledException or FormatException)
        {
            Console.Error.WriteLine($"Repo request failed: {exception.Message}");

            return 1;
        }
    }

    private static void Print(JsonElement repo) =>
        Console.WriteLine($"{repo.GetProperty("id").GetString()}\t{repo.GetProperty("projectId").GetString()}\t{repo.GetProperty("provider").GetString()}");
}
