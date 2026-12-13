using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace Services.WorkItems;

public interface IInvestigationQueue
{
    Task QueueAsync(WorkItemReference item, CancellationToken cancellationToken);
}

public sealed class WorkItemTriggerService(IWorkItemClaimRepository repository)
{
    public async Task<bool> HandleAsync(WorkItemReference item, IInvestigationQueue provider, CancellationToken cancellationToken)
    {
        if (!await repository.TryClaimAsync(item, cancellationToken))
        {
            return false;
        }

        await provider.QueueAsync(item, cancellationToken);

        return true;
    }
}

public sealed class AzureDevOpsWorkItemProvider(WorkItemTriggerService workflow, IHttpClientFactory clients, IConfiguration configuration) : IInvestigationQueue
{
    public async Task<bool> HandleAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var projectId = Required("ProjectId");
        var tag = configuration["AdoWebhook:TriggerTag"] ?? "ai-factory";

        if (!TryGetAddedTag(payload, projectId, tag, out var workItemId))
        {
            return false;
        }

        var organization = Required("Organization");
        _ = Required("PipelineId");
        _ = Required("Pat");

        return await workflow.HandleAsync(new WorkItemReference("azure-devops", organization, projectId, workItemId.ToString()), this, cancellationToken);
    }

    public async Task QueueAsync(WorkItemReference item, CancellationToken cancellationToken)
    {
        var pipelineId = Required("PipelineId");
        var pat = Required("Pat");
        using var client = clients.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(":" + pat)));
        var url = $"https://dev.azure.com/{Uri.EscapeDataString(item.Organization)}/{Uri.EscapeDataString(item.Project)}/_apis/pipelines/{Uri.EscapeDataString(pipelineId)}/runs?api-version=7.1";
        using var response = await client.PostAsJsonAsync(url, new
        {
            templateParameters = new
            {
                workItemId = item.Id
            }
        }, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    public static bool TryGetAddedTag(JsonElement payload, string projectId, string tag, out int workItemId)
    {
        workItemId = 0;

        if (!payload.TryGetProperty("eventType", out var type) || type.GetString() != "workitem.updated" ||
            !payload.TryGetProperty("resourceContainers", out var containers) ||
            !containers.TryGetProperty("project", out var project) ||
            !project.TryGetProperty("id", out var id) || !string.Equals(id.GetString(), projectId, StringComparison.OrdinalIgnoreCase) ||
            !payload.TryGetProperty("resource", out var resource) ||
            !resource.TryGetProperty("workItemId", out var item) || !item.TryGetInt32(out workItemId) || workItemId <= 0 ||
            !resource.TryGetProperty("fields", out var fields) || !fields.TryGetProperty("System.Tags", out var tags) ||
            !tags.TryGetProperty("newValue", out var newValue) || newValue.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var oldTags = tags.TryGetProperty("oldValue", out var oldValue) && oldValue.ValueKind == JsonValueKind.String ? oldValue.GetString() : null;

        return ContainsTag(newValue.GetString(), tag) && !ContainsTag(oldTags, tag);
    }

    private static bool ContainsTag(string? tags, string target) =>
        (tags ?? string.Empty).Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Contains(target, StringComparer.OrdinalIgnoreCase);

    private string Required(string name) => configuration[$"AdoWebhook:{name}"] is { Length: > 0 } value
        ? value : throw new InvalidOperationException($"AdoWebhook:{name} is required.");
}
