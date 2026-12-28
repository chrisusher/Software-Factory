using System.Text.Json.Serialization;

namespace Shared.Agents;

public sealed class AgentDefinition
{
    public const string ReadOnly = "read-only";
    public const string WorkspaceWrite = "workspace-write";

    public string Id { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Instructions { get; init; } = string.Empty;
    [JsonIgnore]
    public string? InstructionsBlobPath
    {
        get; init;
    }
    public string WorkspaceAccessMode { get; init; } = string.Empty;
    public string[] AllowedHandoffTargets { get; init; } = [];
}
