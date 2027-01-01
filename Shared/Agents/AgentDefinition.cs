namespace Shared.Agents;

public sealed class AgentDefinition
{
    public const string ReadOnly = "read-only";
    public const string WorkspaceWrite = "workspace-write";

    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Instructions { get; init; } = string.Empty;
    public string WorkspaceAccessMode { get; init; } = string.Empty;
    public string[] AllowedHandoffTargets { get; init; } = [];
    public AgentDefinitionResource[] Resources { get; init; } = [];
}

public sealed class AgentDefinitionResource
{
    public string Path { get; init; } = string.Empty;
    public string ContentBase64 { get; init; } = string.Empty;
}
