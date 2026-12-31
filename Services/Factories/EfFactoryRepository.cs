using System.Net;
using Microsoft.Azure.Cosmos;
using Microsoft.EntityFrameworkCore;
using Services.Database;
using Shared.Factories;
using Shared.Interfaces;

namespace Services.Factories;

public sealed class EfFactoryRepository(DatabaseContext context) : IFactoryRepository
{
    public Task<List<Factory>> ListAsync(CancellationToken cancellationToken) =>
        context.Factories.AsNoTracking().ToListAsync(cancellationToken);

    public Task<Factory?> FindAsync(string organisationId, string projectId, string id, CancellationToken cancellationToken) =>
        context.Factories.AsNoTracking().SingleOrDefaultAsync(factory =>
            factory.OrganisationId == organisationId && factory.ProjectId == projectId && factory.Id == id, cancellationToken);

    public async Task<bool> TryCreateAsync(Factory factory, CancellationToken cancellationToken)
    {
        context.Factories.Add(factory);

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
            context.Entry(factory).State = EntityState.Detached;
        }
    }

    public async Task<bool> TryUpdateAsync(Factory factory, CancellationToken cancellationToken)
    {
        var existing = await context.Factories.FindAsync([factory.ProjectId, factory.OrganisationId, factory.Id], cancellationToken);

        if (existing is null)
        {
            return false;
        }

        existing.Name = factory.Name;
        await context.SaveChangesAsync(cancellationToken);
        context.Entry(existing).State = EntityState.Detached;

        return true;
    }

    public async Task<bool> TryDeleteAsync(string organisationId, string projectId, string id, CancellationToken cancellationToken)
    {
        var existing = await context.Factories.FindAsync([projectId, organisationId, id], cancellationToken);

        if (existing is null)
        {
            return false;
        }

        context.Factories.Remove(existing);
        await context.SaveChangesAsync(cancellationToken);

        return true;
    }
}
