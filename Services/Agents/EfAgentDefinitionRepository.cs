using System.Net;
using Microsoft.Azure.Cosmos;
using Microsoft.EntityFrameworkCore;
using Services.Database;
using Shared.Agents;

namespace Services.Agents;

public interface IAgentDefinitionRepository
{
    Task<List<AgentDefinition>> ListAsync(CancellationToken cancellationToken);
    Task<bool> ExistsAsync(string id, CancellationToken cancellationToken);
    Task<bool> TryCreateAsync(AgentDefinition definition, CancellationToken cancellationToken);
}

public sealed class EfAgentDefinitionRepository(DatabaseContext context) : IAgentDefinitionRepository
{
    public Task<List<AgentDefinition>> ListAsync(CancellationToken cancellationToken) =>
        context.AgentDefinitions.AsNoTracking().ToListAsync(cancellationToken);

    public Task<bool> ExistsAsync(string id, CancellationToken cancellationToken) =>
        context.AgentDefinitions.AnyAsync(agent => agent.Id == id, cancellationToken);

    public async Task<bool> TryCreateAsync(AgentDefinition definition, CancellationToken cancellationToken)
    {
        context.AgentDefinitions.Add(definition);

        try
        {
            await context.SaveChangesAsync(cancellationToken);

            return true;
        }
        catch (DbUpdateException exception) when (exception.InnerException is CosmosException { StatusCode: HttpStatusCode.Conflict })
        {
            // A concurrent request reserved the same ID in the same partition.
            return false;
        }
        finally
        {
            context.Entry(definition).State = EntityState.Detached;
        }
    }
}
