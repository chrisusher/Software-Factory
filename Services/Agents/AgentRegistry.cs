using System.Text.RegularExpressions;
using Shared.Agents;
using Shared.Enums;
using Shared.Interfaces;

namespace Services.Agents;

public sealed record AgentCreationResult(AgentCreationStatus Status, string? Error = null);

public sealed partial class AgentRegistry(IAgentDefinitionRepository repository, IAgentInstructionsStore instructionsStore)
{
    private const string PlannerId = "planner";
    private const string ImplementerId = "implementer";

    public async Task<IReadOnlyList<AgentDefinition>> ListAsync(CancellationToken cancellationToken)
    {
        var agents = await repository.ListAsync(cancellationToken);

        for (var index = 0; index < agents.Count; index++)
        {
            var agent = agents[index];

            if (string.IsNullOrWhiteSpace(agent.InstructionsBlobPath))
            {
                throw new InvalidOperationException($"Agent '{agent.Id}' has no instructions blob path.");
            }

            agents[index] = CopyWithInstructions(agent, await instructionsStore.ReadAsync(agent.InstructionsBlobPath, cancellationToken));
        }

        agents.AddRange(
        [
            new AgentDefinition
            {
                Id = PlannerId,
                Description = "Inspect the repository and prepare an implementation brief.",
                Instructions = "Inspect the repository and original work item. Identify the affected code and relevant conventions, clarify the expected behavior and acceptance criteria, and decide whether to complete, report a blocker, or hand an implementation brief to implementer.",
                WorkspaceAccessMode = AgentDefinition.ReadOnly,
                AllowedHandoffTargets = [ImplementerId]
            },
            new AgentDefinition
            {
                Id = ImplementerId,
                Description = "Implement the work item and verify the changes.",
                Instructions = "Use the original work item and handoff brief to implement the requested change. Follow repository guidance, run the relevant checks, and report the changes, verification results, and any blockers.",
                WorkspaceAccessMode = AgentDefinition.WorkspaceWrite
            }
        ]);

        return agents.OrderBy(agent => agent.Id, StringComparer.Ordinal).ToArray();
    }

    public async Task<AgentCreationResult> CreateAsync(AgentDefinition? definition, CancellationToken cancellationToken)
    {
        var validationError = Validate(definition);

        if (definition is null || validationError is not null)
        {
            return new(AgentCreationStatus.Invalid, validationError);
        }

        if (IsBuiltIn(definition.Id) || await repository.ExistsAsync(definition.Id, cancellationToken))
        {
            return Duplicate(definition.Id);
        }

        foreach (var target in definition.AllowedHandoffTargets)
        {
            if (!IsBuiltIn(target) && !await repository.ExistsAsync(target, cancellationToken))
            {
                return new(AgentCreationStatus.Invalid, $"Unknown handoff target '{target}'.");
            }
        }

        // Each attempt owns a unique blob, so a losing concurrent create cannot overwrite the winner.
        var blobPath = $"{definition.Id}/{Guid.NewGuid():N}.txt";
        await instructionsStore.WriteAsync(blobPath, definition.Instructions, cancellationToken);
        var stored = new AgentDefinition
        {
            Id = definition.Id,
            Description = definition.Description,
            InstructionsBlobPath = blobPath,
            WorkspaceAccessMode = definition.WorkspaceAccessMode,
            AllowedHandoffTargets = definition.AllowedHandoffTargets
        };

        if (await repository.TryCreateAsync(stored, cancellationToken))
        {
            return new(AgentCreationStatus.Created);
        }

        await instructionsStore.DeleteAsync(blobPath, CancellationToken.None);

        return Duplicate(definition.Id);
    }

    private static AgentDefinition CopyWithInstructions(AgentDefinition agent, string instructions) => new()
    {
        Id = agent.Id,
        Description = agent.Description,
        Instructions = instructions,
        InstructionsBlobPath = agent.InstructionsBlobPath,
        WorkspaceAccessMode = agent.WorkspaceAccessMode,
        AllowedHandoffTargets = agent.AllowedHandoffTargets
    };

    private static string? Validate(AgentDefinition? definition)
    {
        if (definition?.Id is null || !AgentIdPattern().IsMatch(definition.Id))
        {
            return "Agent ID must be 1 to 64 characters, start with a lowercase letter or digit, and contain only lowercase letters, digits, or hyphens.";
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

        return null;
    }

    private static bool IsBuiltIn(string id) => id is PlannerId or ImplementerId;

    private static AgentCreationResult Duplicate(string id) =>
        new(AgentCreationStatus.Duplicate, $"Agent '{id}' already exists.");

    [GeneratedRegex(@"\A[a-z0-9][a-z0-9-]{0,63}\z")]
    private static partial Regex AgentIdPattern();
}
