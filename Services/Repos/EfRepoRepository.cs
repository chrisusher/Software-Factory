using System.Net;
using Microsoft.Azure.Cosmos;
using Microsoft.EntityFrameworkCore;
using Services.Database;
using Shared.Interfaces;
using Shared.Repos;

namespace Services.Repos;

public sealed class EfRepoRepository(DatabaseContext context) : IRepoRepository
{
    public Task<List<Repo>> ListAsync(string projectId, CancellationToken cancellationToken) =>
        context.Repos.AsNoTracking().Where(repo => repo.ProjectId == projectId).ToListAsync(cancellationToken);

    public Task<Repo?> FindAsync(string projectId, string id, CancellationToken cancellationToken) =>
        context.Repos.AsNoTracking().SingleOrDefaultAsync(repo => repo.ProjectId == projectId && repo.Id == id, cancellationToken);

    public async Task<bool> TryCreateAsync(Repo repo, CancellationToken cancellationToken)
    {
        context.Repos.Add(repo);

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
            context.Entry(repo).State = EntityState.Detached;
        }
    }

    public async Task<bool> TryUpdateAsync(Repo repo, CancellationToken cancellationToken)
    {
        var existing = await context.Repos.FindAsync([repo.ProjectId, repo.Id], cancellationToken);

        if (existing is null)
        {
            return false;
        }

        existing.Provider = repo.Provider;
        await context.SaveChangesAsync(cancellationToken);
        context.Entry(existing).State = EntityState.Detached;

        return true;
    }

    public async Task<bool> TryDeleteAsync(string projectId, string id, CancellationToken cancellationToken)
    {
        var existing = await context.Repos.FindAsync([projectId, id], cancellationToken);

        if (existing is null)
        {
            return false;
        }

        context.Repos.Remove(existing);
        await context.SaveChangesAsync(cancellationToken);

        return true;
    }
}
