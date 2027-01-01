using Shared.Enums;

namespace Shared.Agents;

public sealed class Agent
{
    public string Id { get; set; } = string.Empty;
    public string FactoryId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public AgentKind Kind { get; set; } = AgentKind.Custom;
}
