namespace Shared.Agents;

public sealed class Agent
{
    public string Id { get; set; } = string.Empty;
    public string FactoryId { get; set; } = string.Empty;
    public string? DefinitionId
    {
        get; set;
    }
    public string Name { get; set; } = string.Empty;
}
