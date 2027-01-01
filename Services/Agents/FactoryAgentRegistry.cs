using Shared.Agents;
using Shared.Interfaces;
using Shared.Identifiers;

namespace Services.Agents;

public sealed class FactoryAgentRegistry(IAgentRepository agents, IFactoryRepository factories)
{
    public Task<List<Agent>> ListAsync(string factoryId, CancellationToken cancellationToken) =>
        agents.ListAsync(factoryId, cancellationToken);

    public Task<Agent?> FindAsync(string factoryId, string id, CancellationToken cancellationToken) =>
        agents.FindAsync(factoryId, id, cancellationToken);

    public async Task<bool> TryCreateAsync(string factoryId, Agent? agent, CancellationToken cancellationToken)
    {
        if (agent is null || agent.FactoryId != factoryId || string.IsNullOrWhiteSpace(agent.Name) ||
            await factories.FindByIdAsync(factoryId, cancellationToken) is null)
        {
            return false;
        }

        agent.Id = EntityIds.Create();

        return await agents.TryCreateAsync(agent, cancellationToken);
    }

    public async Task<bool?> TryUpdateAsync(string factoryId, string id, Agent? agent, CancellationToken cancellationToken)
    {
        if (agent is null || agent.Id != id || agent.FactoryId != factoryId || string.IsNullOrWhiteSpace(agent.Name))
        {
            return null;
        }

        if (await factories.FindByIdAsync(factoryId, cancellationToken) is null)
        {
            return false;
        }

        return await agents.TryUpdateAsync(agent, cancellationToken);
    }

    public async Task<bool> TryDeleteAsync(string factoryId, string id, CancellationToken cancellationToken) =>
        await factories.FindByIdAsync(factoryId, cancellationToken) is not null &&
        await agents.TryDeleteAsync(factoryId, id, cancellationToken);
}
