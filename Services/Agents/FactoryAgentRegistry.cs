using Shared.Agents;
using Shared.Identifiers;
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
            (agent.DefinitionId is not null && !IsValidDefinitionId(agent.DefinitionId)) ||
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

    private static bool IsValidDefinitionId(string id) => id.Length is > 0 and <= 64 &&
        (id[0] is >= 'a' and <= 'z' || char.IsAsciiDigit(id[0])) &&
        id.All(character => character is >= 'a' and <= 'z' || char.IsAsciiDigit(character) || character == '-');
}
