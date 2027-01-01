using Shared.Agents;

namespace Shared.Interfaces;

public interface IAgentDefinitionRepository
{
    Task<List<AgentDefinition>> ListAsync(CancellationToken cancellationToken);
    Task<bool> ExistsAsync(string id, CancellationToken cancellationToken);
    Task<bool> TryCreateAsync(AgentDefinition definition, CancellationToken cancellationToken);
    Task UpsertAsync(AgentDefinition definition, CancellationToken cancellationToken);
}
