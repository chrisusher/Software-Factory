using System.Net;
using Microsoft.Azure.Cosmos;
using Microsoft.EntityFrameworkCore;
using Services.Database;
using Shared.Interfaces;
using Shared.Organisations;

namespace Services.Organisations;

public sealed class EfOrganisationRepository(DatabaseContext context) : IOrganisationRepository
{
    public Task<List<Organisation>> ListAsync(CancellationToken cancellationToken) =>
        context.Organisations.AsNoTracking().ToListAsync(cancellationToken);

    public Task<Organisation?> FindAsync(string id, CancellationToken cancellationToken) =>
        context.Organisations.AsNoTracking().SingleOrDefaultAsync(organisation => organisation.Id == id, cancellationToken);

    public async Task<bool> TryCreateAsync(Organisation organisation, CancellationToken cancellationToken)
    {
        context.Organisations.Add(organisation);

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
            context.Entry(organisation).State = EntityState.Detached;
        }
    }

    public async Task<bool> TryUpdateAsync(Organisation organisation, CancellationToken cancellationToken)
    {
        var existing = await context.Organisations.FindAsync([organisation.Id], cancellationToken);

        if (existing is null)
        {
            return false;
        }

        existing.AzureDevOpsOrganisationUrl = organisation.AzureDevOpsOrganisationUrl;
        await context.SaveChangesAsync(cancellationToken);
        context.Entry(existing).State = EntityState.Detached;

        return true;
    }

    public async Task<bool> TryDeleteAsync(string id, CancellationToken cancellationToken)
    {
        var existing = await context.Organisations.FindAsync([id], cancellationToken);

        if (existing is null)
        {
            return false;
        }

        context.Organisations.Remove(existing);
        await context.SaveChangesAsync(cancellationToken);

        return true;
    }
}
