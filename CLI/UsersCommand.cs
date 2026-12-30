using System.CommandLine;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Shared.Users;

namespace CLI;

internal static class UsersCommand
{
    public static Command Create(HttpMessageHandler? handler)
    {
        var createId = new Argument<string>("id");
        var createEmail = new Option<string>("--email")
        {
            Required = true
        };
        var createOrganisation = new Option<string>("--organisation-id")
        {
            Required = true
        };
        var createGitHubUsername = new Option<string>("--github-username")
        {
            Required = true
        };
        var create = new Command("create", "Create an account user")
        {
            createId,
            createEmail,
            createOrganisation,
            createGitHubUsername
        };
        create.SetAction(async (result, token) => await SendAsync("Create", HttpMethod.Post, null, new AccountUser
        {
            Id = result.GetValue(createId)!,
            Email = result.GetValue(createEmail)!,
            OrganisationId = result.GetValue(createOrganisation)!,
            GitHubUsername = result.GetValue(createGitHubUsername)!
        }, handler, token));
        var list = new Command("list", "List account users");
        list.SetAction(async (_, token) => await SendAsync("List", HttpMethod.Get, null, null, handler, token));
        var getId = new Argument<string>("id");
        var get = new Command("get", "Read an account user")
        {
            getId
        };
        get.SetAction(async (result, token) => await SendAsync("Read", HttpMethod.Get, result.GetValue(getId), null, handler, token));
        var updateId = new Argument<string>("id");
        var updateEmail = new Option<string>("--email")
        {
            Required = true
        };
        var updateOrganisation = new Option<string>("--organisation-id")
        {
            Required = true
        };
        var updateGitHubUsername = new Option<string>("--github-username")
        {
            Required = true
        };
        var update = new Command("update", "Update an account user")
        {
            updateId,
            updateEmail,
            updateOrganisation,
            updateGitHubUsername
        };
        update.SetAction(async (result, token) => await SendAsync("Update", HttpMethod.Put, result.GetValue(updateId), new AccountUser
        {
            Id = result.GetValue(updateId)!,
            Email = result.GetValue(updateEmail)!,
            OrganisationId = result.GetValue(updateOrganisation)!,
            GitHubUsername = result.GetValue(updateGitHubUsername)!
        }, handler, token));
        var deleteId = new Argument<string>("id");
        var delete = new Command("delete", "Delete an account user")
        {
            deleteId
        };
        delete.SetAction(async (result, token) => await SendAsync("Delete", HttpMethod.Delete, result.GetValue(deleteId), null, handler, token));

        return new Command("users", "Manage account users")
        {
            create,
            list,
            get,
            update,
            delete
        };
    }

    private static async Task<int> SendAsync(string operation, HttpMethod method, string? id, AccountUser? user, HttpMessageHandler? handler, CancellationToken token)
    {
        var keyName = $"AIFACTORY_{operation.ToUpperInvariant()}_USER_KEY";
        var key = Environment.GetEnvironmentVariable(keyName);
        var apiUrl = Environment.GetEnvironmentVariable("AIFACTORY_API_URL") ?? "http://localhost:7071/";

        if (!Uri.TryCreate(apiUrl, UriKind.Absolute, out var api) || !(api.Scheme == Uri.UriSchemeHttps || (api.Scheme == Uri.UriSchemeHttp && api.IsLoopback)))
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
            using var request = new HttpRequestMessage(method, id is null ? "api/users" : $"api/users/{Uri.EscapeDataString(id)}");
            request.Headers.Add("x-functions-key", key);

            if (user is not null)
            {
                request.Content = JsonContent.Create(user);
            }
            using var response = await client.SendAsync(request, token);

            if (!response.IsSuccessStatusCode)
            {
                Console.Error.WriteLine(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden ? $"User access denied. Check {keyName}." : $"User request failed (HTTP {(int)response.StatusCode}).");

                return 1;
            }

            if (response.StatusCode == HttpStatusCode.NoContent)
            {
                Console.WriteLine($"Deleted user '{id}'.");
            }
            else if (method == HttpMethod.Get)
            {
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
                IEnumerable<JsonElement> entries = json.RootElement.ValueKind == JsonValueKind.Array
                    ? json.RootElement.EnumerateArray().ToArray()
                    : [json.RootElement];

                foreach (var entry in entries)
                {
                    Console.WriteLine($"{entry.GetProperty("id").GetString()}\t{entry.GetProperty("email").GetString()}\t{entry.GetProperty("organisationId").GetString()}\t{entry.GetProperty("gitHubUsername").GetString()}");
                }
            }
            else
            {
                Console.WriteLine($"User '{user!.Id}' saved.");
            }

            return 0;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException)
        {
            Console.Error.WriteLine($"User request failed: {exception.Message}");

            return 1;
        }
    }
}
