using System.CommandLine;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Shared.Enums;
using Shared.Organisations;

namespace CLI;

internal static class OrganisationsCommand
{
    public static Command Create(HttpMessageHandler? handler)
    {
        var id = new Argument<string>("id");
        var url = new Option<string>("--azure-devops-url")
        {
            Required = true
        };
        var create = new Command("create", "Create an Azure DevOps organisation")
        {
            id,
            url
        };
        create.SetAction(async (result, token) => await SendAsync(CliRequestOperation.Create, null,
            new Organisation
            {
                Id = result.GetValue(id)!,
                AzureDevOpsOrganisationUrl = result.GetValue(url)!
            }, handler, token));

        var list = new Command("list", "List Azure DevOps organisations");
        list.SetAction(async (_, token) => await SendAsync(CliRequestOperation.List, null, null, handler, token));

        var getId = new Argument<string>("id");
        var get = new Command("get", "Read an Azure DevOps organisation")
        {
            getId
        };
        get.SetAction(async (result, token) => await SendAsync(CliRequestOperation.Read, result.GetValue(getId), null, handler, token));

        var updateId = new Argument<string>("id");
        var updateUrl = new Option<string>("--azure-devops-url")
        {
            Required = true
        };
        var update = new Command("update", "Update an Azure DevOps organisation")
        {
            updateId,
            updateUrl
        };
        update.SetAction(async (result, token) => await SendAsync(CliRequestOperation.Update, result.GetValue(updateId),
            new Organisation
            {
                Id = result.GetValue(updateId)!,
                AzureDevOpsOrganisationUrl = result.GetValue(updateUrl)!
            }, handler, token));

        var deleteId = new Argument<string>("id");
        var delete = new Command("delete", "Delete an Azure DevOps organisation")
        {
            deleteId
        };
        delete.SetAction(async (result, token) => await SendAsync(CliRequestOperation.Delete, result.GetValue(deleteId), null, handler, token));

        return new Command("organisations", "Manage Azure DevOps organisations")
        {
            create,
            list,
            get,
            update,
            delete
        };
    }

    private static async Task<int> SendAsync(CliRequestOperation operation, string? id, Organisation? organisation,
        HttpMessageHandler? handler, CancellationToken cancellationToken)
    {
        var keyName = operation.GetFunctionKeyName(CliRequestResource.Organisation);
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
            var path = id is null ? "api/organisations" : $"api/organisations/{Uri.EscapeDataString(id)}";
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Add("x-functions-key", key);

            if (organisation is not null)
            {
                request.Content = JsonContent.Create(organisation);
            }

            using var response = await client.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                Console.Error.WriteLine(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                    ? $"Organisation access denied. Check {keyName}."
                    : $"Organisation request failed (HTTP {(int)response.StatusCode}).");

                return 1;
            }

            if (response.StatusCode == HttpStatusCode.NoContent)
            {
                Console.WriteLine($"Deleted organisation '{id}'.");
            }
            else if (method == HttpMethod.Get)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                using var document = JsonDocument.Parse(body);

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
                Console.WriteLine($"{(method == HttpMethod.Post ? "Created" : "Updated")} organisation '{organisation!.Id}'.");
            }

            return 0;
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or JsonException or TaskCanceledException or FormatException)
        {
            Console.Error.WriteLine($"Organisation request failed: {exception.Message}");

            return 1;
        }
    }

    private static void Print(JsonElement organisation) =>
        Console.WriteLine($"{organisation.GetProperty("id").GetString()}\t{organisation.GetProperty("azureDevOpsOrganisationUrl").GetString()}");
}
