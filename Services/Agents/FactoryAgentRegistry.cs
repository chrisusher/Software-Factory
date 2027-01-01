using Shared.Agents;
using Shared.Interfaces;

namespace Services.Agents;

public sealed class FactoryAgentRegistry(IAgentRepository agents, IFactoryRepository factories)
{
    public async Task<List<Agent>?> ListAsync(string factoryId, CancellationToken cancellationToken)
    {
        var factory = await factories.FindByIdAsync(factoryId, cancellationToken);

        return factory is null ? null : await agents.ListAsync(factoryId, cancellationToken);
    }

    public Task<Agent?> FindAsync(string factoryId, string id, CancellationToken cancellationToken) =>
        agents.FindAsync(factoryId, id, cancellationToken);

    public async Task<bool> TryCreateAsync(string factoryId, Agent? agent, CancellationToken cancellationToken)
    {
        if (agent is null || agent.FactoryId != factoryId || string.IsNullOrWhiteSpace(agent.Name) ||
            (!string.IsNullOrEmpty(agent.Id) && agent.Id.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-')) ||
            await factories.FindByIdAsync(factoryId, cancellationToken) is null)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(agent.Id))
        {
            agent.Id = Guid.NewGuid().ToString("N");
        }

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
