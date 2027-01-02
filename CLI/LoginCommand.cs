using System.CommandLine;
using System.Text.Json;
using Shared.Authentication;
using Shared.Enums;

namespace CLI;

internal static class LoginCommand
{
    private const string DEFAULT_API_URL = "http://localhost:7071/";
    private const string DEFAULT_WEB_URL = "http://localhost:5133/frontend/";

    public static Task<int> InvokeAsync(string[] args, HttpMessageHandler? handler = null) =>
        CreateRootCommand(handler).Parse(args).InvokeAsync();

    public static Task<int> InvokeLineAsync(string command, HttpMessageHandler? handler = null) =>
        CreateRootCommand(handler).Parse(command).InvokeAsync();

    private static RootCommand CreateRootCommand(HttpMessageHandler? handler)
    {
        var email = new Argument<string>("email")
        {
            Description = "Email address of an existing account."
        };
        var apiUrl = new Option<string?>("--api-url")
        {
            Description = "API base URL (default: http://localhost:7071/; or set AIFACTORY_API_URL)."
        };
        var webUrl = new Option<string?>("--web-url")
        {
            Description = "Web app base URL (default: http://localhost:5133/frontend/; or set AIFACTORY_WEB_URL)."
        };
        var login = new Command("login", "Sign in using a device code")
        {
            email,
            apiUrl,
            webUrl
        };
        login.SetAction(async (result, cancellationToken) => await RunAsync(
            result.GetValue(email)!,
            result.GetValue(apiUrl) ?? Environment.GetEnvironmentVariable("AIFACTORY_API_URL") ?? DEFAULT_API_URL,
            result.GetValue(webUrl) ?? Environment.GetEnvironmentVariable("AIFACTORY_WEB_URL") ?? DEFAULT_WEB_URL,
            cancellationToken, handler));

        return new RootCommand("AI Factory")
        {
            login,
            AgentsCommand.Create(handler),
            FactoryAgentsCommand.Create(handler),
            FactoriesCommand.Create(handler),
            OrganisationsCommand.Create(handler),
            ProjectsCommand.Create(handler),
            ReposCommand.Create(handler),
            ProjectMemoriesCommand.Create(handler),
            UsersCommand.Create(handler),
            SetupCommand.CreateCommand(),
            InvestigateCommand.Create(),
            ImplementCommand.Create()
        };
    }

    private static async Task<int> RunAsync(string email, string? apiUrl, string? webUrl, CancellationToken cancellationToken, HttpMessageHandler? handler)
    {
        if (!TryBaseUri(apiUrl, out var api) || !TryBaseUri(webUrl, out var web))
        {
            Console.Error.WriteLine("API and web URLs must be absolute HTTPS URLs (HTTP is allowed for localhost).");

            return 1;
        }

        try
        {
            using var client = handler is null ? new HttpClient() : new HttpClient(handler);
            client.BaseAddress = api;
            client.Timeout = TimeSpan.FromSeconds(30);
            using var startResponse = await client.PostAsJsonAsync("api/device-login/start", new StartDeviceLoginRequest(email), cancellationToken);

            if (!startResponse.IsSuccessStatusCode)
            {
                Console.Error.WriteLine(startResponse.StatusCode == System.Net.HttpStatusCode.NotFound
                    ? "No account was found for that email address."
                    : $"Could not start device login (HTTP {(int)startResponse.StatusCode}).");

                return 1;
            }

            var session = await startResponse.Content.ReadFromJsonAsync<StartDeviceLoginResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("The API returned an empty device session.");
            Console.WriteLine($"Open {new Uri(web!, "device")}");
            Console.WriteLine($"Enter code: {session.UserCode}");
            Console.WriteLine($"Waiting for approval until {session.ExpiresAt.LocalDateTime:g}...");

            while (DateTimeOffset.UtcNow < session.ExpiresAt)
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(session.PollIntervalSeconds, 1, 30)), cancellationToken);
                using var pollResponse = await client.PostAsJsonAsync("api/device-login/poll", new PollDeviceLoginRequest(session.DeviceCode), cancellationToken);
                pollResponse.EnsureSuccessStatusCode();
                var poll = await pollResponse.Content.ReadFromJsonAsync<PollDeviceLoginResponse>(cancellationToken: cancellationToken)
                    ?? throw new InvalidOperationException("The API returned an empty response.");

                if (poll.Status == DeviceLoginStatus.Pending)
                {
                    continue;
                }

                if (poll.Status != DeviceLoginStatus.Approved || string.IsNullOrEmpty(poll.Token) || poll.ExpiresAt is null)
                {
                    Console.Error.WriteLine("The device login expired or was invalid. Start again.");

                    return 1;
                }

                await SaveCredentialsAsync(new StoredCredentials(email, api!.AbsoluteUri, poll.Token, poll.ExpiresAt.Value), cancellationToken);
                Console.WriteLine($"Signed in as {email}. Session expires at {poll.ExpiresAt.Value.LocalDateTime:g}.");

                return 0;
            }

            Console.Error.WriteLine("The device login expired. Start again.");

            return 1;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Console.Error.WriteLine("Login cancelled.");

            return 1;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Console.Error.WriteLine($"Login failed: {ex.Message}");

            return 1;
        }
    }

    private static bool TryBaseUri(string? value, out Uri? result)
    {
        result = null;

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            !(uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)) ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            return false;
        }

        result = new Uri(uri.AbsoluteUri.TrimEnd('/') + "/");

        return true;
    }

    private static async Task SaveCredentialsAsync(StoredCredentials credentials, CancellationToken cancellationToken)
    {
        var configDir = Environment.GetEnvironmentVariable("AIFACTORY_CONFIG_DIR")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "aifactory");

        if (!Path.IsPathFullyQualified(configDir))
        {
            throw new IOException("The credentials directory must be an absolute path.");
        }

        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(configDir);
        }
        else
        {
            Directory.CreateDirectory(configDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var permissions = File.GetUnixFileMode(configDir);
            var others = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;

            if ((permissions & others) != 0)
            {
                throw new IOException("The credentials directory must not be accessible by group or other users.");
            }
        }

        var target = Path.Combine(configDir, "credentials.json");
        var temporary = Path.Combine(configDir, $".{Guid.NewGuid():N}.tmp");

        try
        {
            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None
            };

            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            await using (var stream = new FileStream(temporary, options))
            {
                await JsonSerializer.SerializeAsync(stream, credentials, cancellationToken: cancellationToken);
            }

            File.Move(temporary, target, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private sealed record StoredCredentials(string Email, string ApiUrl, string Token, DateTimeOffset ExpiresAt);
}
