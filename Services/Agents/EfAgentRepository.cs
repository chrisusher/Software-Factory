using System.Net;
using Microsoft.Azure.Cosmos;
using Microsoft.EntityFrameworkCore;
using Services.Database;
using Shared.Agents;
using Shared.Interfaces;

namespace Services.Agents;

public sealed class EfAgentRepository(DatabaseContext context) : IAgentRepository
{
    public Task<List<Agent>> ListAsync(string factoryId, CancellationToken cancellationToken) =>
        context.Agents.AsNoTracking().Where(agent => agent.FactoryId == factoryId).ToListAsync(cancellationToken);

    public async Task<Agent?> FindAsync(string factoryId, string id, CancellationToken cancellationToken)
    {
        var agent = await context.Agents.FindAsync([factoryId, id], cancellationToken);

        if (agent is not null)
        {
            context.Entry(agent).State = EntityState.Detached;
        }

        return agent;
    }

    public async Task<bool> TryCreateAsync(Agent agent, CancellationToken cancellationToken)
    {
        context.Agents.Add(agent);

        try
        {
            await context.SaveChangesAsync(cancellationToken);

            return true;
        }
        catch (DbUpdateException exception) when (exception.InnerException is CosmosException { StatusCode: HttpStatusCode.Conflict })
        {
            return false;
        }
        finally
        {
            context.Entry(agent).State = EntityState.Detached;
        }
    }

    public async Task<bool> TryUpdateAsync(Agent agent, CancellationToken cancellationToken)
    {
        var existing = await context.Agents.FindAsync([agent.FactoryId, agent.Id], cancellationToken);

        if (existing is null)
        {
            return false;
        }

        existing.Name = agent.Name;
        existing.Kind = agent.Kind;
        await context.SaveChangesAsync(cancellationToken);
        context.Entry(existing).State = EntityState.Detached;

        return true;
    }

    public async Task<bool> TryDeleteAsync(string factoryId, string id, CancellationToken cancellationToken)
    {
        var existing = await context.Agents.FindAsync([factoryId, id], cancellationToken);

        if (existing is null)
        {
            return false;
        }

        context.Agents.Remove(existing);
        await context.SaveChangesAsync(cancellationToken);

        return true;
    }
}
