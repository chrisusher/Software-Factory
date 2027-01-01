using System.Text.RegularExpressions;
using Shared.Agents;
using Shared.Enums;
using Shared.Interfaces;
using Shared.Identifiers;

namespace Services.Agents;

public sealed record AgentCreationResult(AgentCreationStatus Status, string? Error = null);

public sealed partial class AgentRegistry(IAgentDefinitionRepository repository)
{
    public async Task<IReadOnlyList<AgentDefinition>> ListAsync(CancellationToken cancellationToken)
    {
        var agents = await repository.ListAsync(cancellationToken);

        return agents.OrderBy(agent => agent.Id, StringComparer.Ordinal).ToArray();
    }

    public async Task<AgentCreationResult> CreateAsync(AgentDefinition? definition, CancellationToken cancellationToken)
    {
        if (definition is not null)
        {
            definition.Id = EntityIds.Create();
        }

        var validationError = Validate(definition);

        if (definition is null || validationError is not null)
        {
            return new(AgentCreationStatus.Invalid, validationError);
        }

        if (await repository.ExistsAsync(definition.Id, cancellationToken))
        {
            return Duplicate(definition.Id);
        }

        foreach (var target in definition.AllowedHandoffTargets)
        {
            if (!await repository.ExistsAsync(target, cancellationToken))
            {
                return new(AgentCreationStatus.Invalid, $"Unknown handoff target '{target}'.");
            }
        }

        if (await repository.TryCreateAsync(definition, cancellationToken))
        {
            return new(AgentCreationStatus.Created);
        }

        return Duplicate(definition.Id);
    }

    public async Task<string?> SyncAsync(string id, AgentDefinition? definition, CancellationToken cancellationToken)
    {
        if (definition is null || definition.Id != id)
        {
            return "Agent ID must match the route ID.";
        }

        var exists = await repository.ExistsAsync(id, cancellationToken);
        var validationError = Validate(definition, allowLegacyId: exists);

        if (validationError is not null)
        {
            return validationError;
        }

        foreach (var target in definition.AllowedHandoffTargets)
        {
            if (target != id && !await repository.ExistsAsync(target, cancellationToken))
            {
                return $"Unknown handoff target '{target}'.";
            }
        }

        await repository.UpsertAsync(definition, cancellationToken);

        return null;
    }

    private static string? Validate(AgentDefinition? definition, bool allowLegacyId = false)
    {
        if (definition?.Id is null ||
            (!EntityIds.IsValid(definition.Id) && definition.Id is not ("planner" or "implementer") && !allowLegacyId))
        {
            return "New agent IDs must be eight lowercase alphanumeric characters; planner and implementer are reserved.";
        }

        if (string.IsNullOrWhiteSpace(definition.Description) || string.IsNullOrWhiteSpace(definition.Instructions))
        {
            return "Description and instructions are required.";
        }

        if (definition.WorkspaceAccessMode is not (AgentDefinition.ReadOnly or AgentDefinition.WorkspaceWrite))
        {
            return "Workspace access mode must be 'read-only' or 'workspace-write'.";
        }

        if (definition.AllowedHandoffTargets is null ||
            definition.AllowedHandoffTargets.Any(target => target is null || !AgentIdPattern().IsMatch(target)))
        {
            return "Allowed handoff targets must be an array of valid agent IDs.";
        }

        if (definition.AllowedHandoffTargets.Contains(definition.Id, StringComparer.Ordinal))
        {
            return "An agent cannot hand off to itself.";
        }

        if (definition.AllowedHandoffTargets.Distinct(StringComparer.Ordinal).Count() != definition.AllowedHandoffTargets.Length)
        {
            return "Allowed handoff targets must be unique.";
        }

        if (definition.Resources is null ||
            definition.Resources.Any(resource => resource is null || !IsValidResource(resource)) ||
            definition.Resources.Select(resource => resource.Path).Distinct(StringComparer.Ordinal).Count() != definition.Resources.Length)
        {
            return "Agent resources must have unique relative paths and valid base64 content.";
        }

        return null;
    }

    private static bool IsValidResource(AgentDefinitionResource resource)
    {
        var path = resource.Path;

        if (string.IsNullOrWhiteSpace(path) || resource.ContentBase64 is null ||
            path.StartsWith("/", StringComparison.Ordinal) || path.Contains('\\') ||
            path.Equals("AGENT.md", StringComparison.OrdinalIgnoreCase) ||
            path.Split('/').Any(segment => segment.Length == 0 || segment is "." or ".."))
        {
            return false;
        }

        try
        {
            _ = Convert.FromBase64String(resource.ContentBase64);

            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static AgentCreationResult Duplicate(string id) =>
        new(AgentCreationStatus.Duplicate, $"Agent '{id}' already exists.");

    [GeneratedRegex(@"\A[a-z0-9][a-z0-9-]{0,63}\z")]
    private static partial Regex AgentIdPattern();
}
