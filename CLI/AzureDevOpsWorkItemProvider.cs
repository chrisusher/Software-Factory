using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json.Nodes;
using Shared.Enums;
using Shared.Interfaces;
using Shared.WorkItems;

namespace CLI;

internal sealed class AzureDevOpsWorkItemProvider : IWorkItemProvider
{
    private readonly HttpClient _client;

    public AzureDevOpsWorkItemProvider(string organization, string project, string pat, HttpMessageHandler? handler = null)
    {
        _client = handler is null ? new HttpClient() : new HttpClient(handler);
        _client.BaseAddress = new Uri($"https://dev.azure.com/{Uri.EscapeDataString(organization)}/{Uri.EscapeDataString(project)}/");
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($":{pat}")));
    }

    public async Task<InvestigationWorkItem> GetAsync(int id, CancellationToken cancellationToken)
    {
        var item = await GetItemAsync(id, cancellationToken);

        return new(item["fields"]?["System.Title"]?.GetValue<string>(), item["fields"]?["System.Description"]?.GetValue<string>());
    }

    private async Task<JsonNode> GetItemAsync(int id, CancellationToken cancellationToken)
    {
        using var response = await _client.GetAsync($"_apis/wit/workitems/{id}?api-version=7.1", cancellationToken);
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<JsonNode>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Azure DevOps returned an empty work item.");
    }

    public async Task<bool> HasAgentTagAsync(int id, string agent, CancellationToken cancellationToken)
    {
        var currentAgent = await GetCurrentAgentTagAsync(id, cancellationToken);

        return currentAgent is not null && currentAgent.Equals(agent, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<string?> GetCurrentAgentTagAsync(int id, CancellationToken cancellationToken)
    {
        var item = await GetItemAsync(id, cancellationToken);

        return GetCurrentAgentTag(item);
    }

    private static string? GetCurrentAgentTag(JsonNode item)
    {
        var tags = item["fields"]?["System.Tags"]?.GetValue<string>() ?? string.Empty;
        var agentTags = tags.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(tag => tag.StartsWith("ai-factory:", StringComparison.OrdinalIgnoreCase)).ToArray();

        return agentTags.Length == 1 ? agentTags[0]["ai-factory:".Length..] : null;
    }

    public async Task<AgentHandoff?> GetHandoffAsync(int id, CancellationToken cancellationToken)
    {
        // A newer comment can be a pending transfer. The current tag identifies
        // which saved state has actually been committed to start a pipeline.
        var item = await GetItemAsync(id, cancellationToken);
        var currentAgent = GetCurrentAgentTag(item);

        if (currentAgent is null)
        {
            return null;
        }
        var original = new InvestigationWorkItem(item["fields"]?["System.Title"]?.GetValue<string>(), item["fields"]?["System.Description"]?.GetValue<string>());

        string? continuation = null;
        do
        {
            var path = $"_apis/wit/workitems/{id}/comments?$top=200&order=desc&api-version=7.1-preview.4";

            if (continuation is not null)
            {
                path += "&continuationToken=" + Uri.EscapeDataString(continuation);
            }
            using var response = await _client.GetAsync(path, cancellationToken);
            response.EnsureSuccessStatusCode();
            var page = await response.Content.ReadFromJsonAsync<JsonNode>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Azure DevOps returned an empty comment page.");

            foreach (var comment in page["comments"]?.AsArray() ?? throw new InvalidOperationException("Azure DevOps returned no comments array."))
            {
                var state = AgentHandoffTicket.Parse(comment?["text"]?.GetValue<string>(), original);

                if (state is not null && state.Target.Equals(currentAgent, StringComparison.OrdinalIgnoreCase))
                {
                    return state;
                }
            }
            continuation = page["continuationToken"]?.GetValue<string>();
        } while (!string.IsNullOrEmpty(continuation));

        return null;
    }

    public async Task WriteHandoffAsync(int id, AgentHandoff handoff, CancellationToken cancellationToken)
    {
        // The comment is durable before changing the tag that starts another pipeline.
        await AddCommentAsync(id, AgentHandoffTicket.Format(handoff), cancellationToken);
        await SetAgentTagAsync(id, handoff.Target, cancellationToken);
    }

    public async Task SetAgentTagAsync(int id, string agent, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var item = await GetItemAsync(id, cancellationToken);
            var revision = item["rev"]?.GetValue<int>() ?? throw new InvalidOperationException("Work item revision is missing.");
            var currentTags = item["fields"]?["System.Tags"]?.GetValue<string>();
            var tags = (currentTags ?? string.Empty)
                .Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Where(tag => !tag.StartsWith("ai-factory:", StringComparison.OrdinalIgnoreCase))
                .Append("ai-factory:" + agent);
            using var request = new HttpRequestMessage(HttpMethod.Patch, $"_apis/wit/workitems/{id}?api-version=7.1");
            request.Content = JsonContent.Create(new object[]
            {
                new
                {
                    op = "test",
                    path = "/rev",
                    value = revision
                },
                new
                {
                    op = currentTags is null ? "add" : "replace",
                    path = "/fields/System.Tags",
                    value = string.Join("; ", tags)
                }
            });
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json-patch+json");
            using var response = await _client.SendAsync(request, cancellationToken);

            if (response.IsSuccessStatusCode)
            {
                return;
            }

            if ((int)response.StatusCode is not (400 or 409 or 412))
            {
                response.EnsureSuccessStatusCode();
            }
        }

        throw new InvalidOperationException("Could not update work item agent tag after concurrent changes.");
    }

    public async Task AddCommentAsync(int id, string text, CancellationToken cancellationToken)
    {
        var html = HtmlEncoder.Default.Encode(text).Replace("\n", "<br>");
        using var response = await _client.PostAsJsonAsync($"_apis/wit/workItems/{id}/comments?api-version=7.1-preview.4", new
        {
            text = html
        }, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    public async Task SetStatusAsync(int id, InvestigationStatus status, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var item = await GetItemAsync(id, cancellationToken);
            var revision = item["rev"]?.GetValue<int>() ?? throw new InvalidOperationException("Work item revision is missing.");

            var currentTags = item["fields"]?["System.Tags"]?.GetValue<string>();
            var tags = (currentTags ?? string.Empty)
                .Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Where(tag => !tag.Equals("ai-factory-running", StringComparison.OrdinalIgnoreCase) &&
                    !tag.Equals("ai-factory-completed", StringComparison.OrdinalIgnoreCase) &&
                    !tag.Equals("ai-factory-failed", StringComparison.OrdinalIgnoreCase))
                .Append(status switch
                {
                    InvestigationStatus.Running => "ai-factory-running",
                    InvestigationStatus.Completed => "ai-factory-completed",
                    InvestigationStatus.Failed => "ai-factory-failed",
                    _ => throw new ArgumentOutOfRangeException(nameof(status))
                });

            using var request = new HttpRequestMessage(HttpMethod.Patch, $"_apis/wit/workitems/{id}?api-version=7.1");
            request.Content = JsonContent.Create(new object[]
            {
                new
                {
                    op = "test",
                    path = "/rev",
                    value = revision
                },
                new
                {
                    op = currentTags is null ? "add" : "replace",
                    path = "/fields/System.Tags",
                    value = string.Join("; ", tags)
                }
            });
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json-patch+json");
            using var response = await _client.SendAsync(request, cancellationToken);

            if (response.IsSuccessStatusCode)
            {
                return;
            }

            if ((int)response.StatusCode != 409 && (int)response.StatusCode != 412 && (int)response.StatusCode != 400)
            {
                response.EnsureSuccessStatusCode();
            }
        }

        throw new InvalidOperationException("Could not update work item status after concurrent changes.");
    }

    public void Dispose() => _client.Dispose();
}
