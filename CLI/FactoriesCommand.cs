using System.CommandLine;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Shared.Factories;

namespace CLI;

internal static class FactoriesCommand
{
    public static Command Create(HttpMessageHandler? handler)
    {
        var createOrganisationId = new Option<string>("--organisation-id")
        {
            Required = true
        };
        var createProjectId = new Option<string>("--project-id")
        {
            Required = true
        };
        var createName = new Option<string>("--name")
        {
            Required = true
        };
        var create = new Command("create", "Create a factory")
        {
            createOrganisationId,
            createProjectId,
            createName
        };
        create.SetAction(async (result, token) => await SendAsync("Create", HttpMethod.Post, null, result.GetValue(createProjectId), null, new Factory
        {
            OrganisationId = result.GetValue(createOrganisationId)!,
            ProjectId = result.GetValue(createProjectId)!,
            Name = result.GetValue(createName)!
        }, handler, token));

        var listProjectId = new Argument<string>("project-id");
        var list = new Command("list", "List factories")
        {
            listProjectId
        };
        list.SetAction(async (result, token) => await SendAsync("List", HttpMethod.Get,
            null, result.GetValue(listProjectId), null, null, handler, token));

        var getOrganisationId = new Argument<string>("organisation-id");
        var getProjectId = new Argument<string>("project-id");
        var getId = new Argument<string>("id");
        var get = new Command("get", "Read a factory")
        {
            getOrganisationId,
            getProjectId,
            getId
        };
        get.SetAction(async (result, token) => await SendAsync("Read", HttpMethod.Get,
            result.GetValue(getOrganisationId), result.GetValue(getProjectId), result.GetValue(getId), null, handler, token));

        var updateId = new Argument<string>("id");
        var updateOrganisationId = new Option<string>("--organisation-id")
        {
            Required = true
        };
        var updateProjectId = new Option<string>("--project-id")
        {
            Required = true
        };
        var updateName = new Option<string>("--name")
        {
            Required = true
        };
        var update = new Command("update", "Update a factory")
        {
            updateId,
            updateOrganisationId,
            updateProjectId,
            updateName
        };
        update.SetAction(async (result, token) => await SendAsync("Update", HttpMethod.Put,
            result.GetValue(updateOrganisationId), result.GetValue(updateProjectId), result.GetValue(updateId), new Factory
            {
                Id = result.GetValue(updateId)!,
                OrganisationId = result.GetValue(updateOrganisationId)!,
                ProjectId = result.GetValue(updateProjectId)!,
                Name = result.GetValue(updateName)!
            }, handler, token));

        var deleteOrganisationId = new Argument<string>("organisation-id");
        var deleteProjectId = new Argument<string>("project-id");
        var deleteId = new Argument<string>("id");
        var delete = new Command("delete", "Delete a factory")
        {
            deleteOrganisationId,
            deleteProjectId,
            deleteId
        };
        delete.SetAction(async (result, token) => await SendAsync("Delete", HttpMethod.Delete,
            result.GetValue(deleteOrganisationId), result.GetValue(deleteProjectId), result.GetValue(deleteId), null, handler, token));

        return new Command("factories", "Manage factories")
        {
            create,
            list,
            get,
            update,
            delete
        };
    }

    private static async Task<int> SendAsync(string operation, HttpMethod method, string? organisationId, string? projectId, string? id,
        Factory? factory, HttpMessageHandler? handler, CancellationToken cancellationToken)
    {
        var keyName = $"AIFACTORY_{operation.ToUpperInvariant()}_FACTORY_KEY";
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
            var path = $"api/projects/{Uri.EscapeDataString(projectId!)}/factories";

            if (id is not null)
            {
                path += $"/{Uri.EscapeDataString(organisationId!)}/{Uri.EscapeDataString(id)}";
            }
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Add("x-functions-key", key);

            if (factory is not null)
            {
                request.Content = method == HttpMethod.Post
                    ? JsonContent.Create(new
                    {
                        factory.OrganisationId,
                        factory.ProjectId,
                        factory.Name
                    })
                    : JsonContent.Create(factory);
            }

            using var response = await client.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                Console.Error.WriteLine(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                    ? $"Factory access denied. Check {keyName}."
                    : $"Factory request failed (HTTP {(int)response.StatusCode}).");

                return 1;
            }

            if (response.StatusCode == HttpStatusCode.NoContent)
            {
                Console.WriteLine($"Deleted factory '{id}'.");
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
                    Console.WriteLine($"Created factory '{document.RootElement.GetProperty("id").GetString()}'.");
                }
                else
                {
                    Console.WriteLine($"Updated factory '{factory!.Id}'.");
                }
            }

            return 0;
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or JsonException or TaskCanceledException or FormatException)
        {
            Console.Error.WriteLine($"Factory request failed: {exception.Message}");

            return 1;
        }
    }

    private static void Print(JsonElement factory) =>
        Console.WriteLine($"{factory.GetProperty("id").GetString()}\t{factory.GetProperty("organisationId").GetString()}\t{factory.GetProperty("projectId").GetString()}\t{factory.GetProperty("name").GetString()}");
}
