using System.Net.Http.Headers;
using System.Text;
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

        if (!TryGetTrigger(payload, projectId, tag, out var workItemId, out var agent, out var revision))
        {
            return false;
        }

        var organization = Required("Organization");
        _ = Required("PipelineId");
        _ = Required("Pat");

        return await workflow.HandleAsync(new WorkItemReference("azure-devops", organization, projectId, workItemId.ToString(), revision is null ? null : $"handoff:{revision}", agent), this, cancellationToken);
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
                workItemId = item.Id,
                agentId = item.Agent ?? "planner",
                handoffRevision = item.TriggerId?.StartsWith("handoff:", StringComparison.Ordinal) == true ? item.TriggerId[8..] : "0"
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

    public static bool TryGetTrigger(JsonElement payload, string projectId, string triggerTag, out int workItemId, out string? agent, out int? revision)
    {
        agent = null;
        revision = null;

        if (TryGetAddedTag(payload, projectId, triggerTag, out workItemId))
        {
            return true;
        }

        if (!payload.TryGetProperty("eventType", out var type) || type.GetString() != "workitem.updated" ||
            !payload.TryGetProperty("resourceContainers", out var containers) ||
            !containers.TryGetProperty("project", out var project) ||
            !project.TryGetProperty("id", out var projectValue) || !string.Equals(projectValue.GetString(), projectId, StringComparison.OrdinalIgnoreCase) ||
            !payload.TryGetProperty("resource", out var resource) ||
            !resource.TryGetProperty("workItemId", out var item) || !item.TryGetInt32(out workItemId) || workItemId <= 0 ||
            !resource.TryGetProperty("rev", out var rev) || !rev.TryGetInt32(out var revisionValue) || revisionValue <= 0 ||
            !resource.TryGetProperty("fields", out var fields) || !fields.TryGetProperty("System.Tags", out var tags) ||
            !tags.TryGetProperty("newValue", out var newValue) || newValue.ValueKind != JsonValueKind.String)
        {
            workItemId = 0;

            return false;
        }

        var current = (newValue.GetString() ?? string.Empty).Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var previous = tags.TryGetProperty("oldValue", out var oldValue) && oldValue.ValueKind == JsonValueKind.String ? oldValue.GetString() : null;
        var currentAgents = current.Where(value => value.StartsWith("ai-factory:", StringComparison.OrdinalIgnoreCase)).ToArray();

        if (!current.Contains(triggerTag, StringComparer.OrdinalIgnoreCase) || currentAgents.Length != 1 || ContainsTag(previous, currentAgents[0]))
        {
            return false;
        }

        var candidate = currentAgents[0]["ai-factory:".Length..];

        if (candidate.Length is < 1 or > 64 || candidate.Any(c => !(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')) || candidate[0] == '-')
        {
            return false;
        }

        agent = candidate;
        revision = revisionValue;

        return true;
    }

    private static bool ContainsTag(string? tags, string target) =>
        (tags ?? string.Empty).Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Contains(target, StringComparer.OrdinalIgnoreCase);

    private string Required(string name) => configuration[$"AdoWebhook:{name}"] is { Length: > 0 } value
        ? value : throw new InvalidOperationException($"AdoWebhook:{name} is required.");
}
