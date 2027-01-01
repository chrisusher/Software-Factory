using Shared.Agents;

namespace Shared.Interfaces;

public interface IAgentRepository
{
    Task<List<Agent>> ListAsync(string factoryId, CancellationToken cancellationToken);
    Task<Agent?> FindAsync(string factoryId, string id, CancellationToken cancellationToken);
    Task<bool> TryCreateAsync(Agent agent, CancellationToken cancellationToken);
    Task<bool> TryUpdateAsync(Agent agent, CancellationToken cancellationToken);
    Task<bool> TryDeleteAsync(string factoryId, string id, CancellationToken cancellationToken);
}
