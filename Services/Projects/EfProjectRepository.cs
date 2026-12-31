using System.Net;
using Microsoft.Azure.Cosmos;
using Microsoft.EntityFrameworkCore;
using Services.Database;
using Shared.Interfaces;
using Shared.Projects;

namespace Services.Projects;

public sealed class EfProjectRepository(DatabaseContext context) : IProjectRepository
{
    public Task<List<Project>> ListAsync(CancellationToken cancellationToken) =>
        context.Projects.AsNoTracking().ToListAsync(cancellationToken);

    public Task<Project?> FindByIdAsync(string id, CancellationToken cancellationToken) =>
        context.Projects.AsNoTracking().SingleOrDefaultAsync(project => project.Id == id, cancellationToken);

    public Task<Project?> FindAsync(string organisationId, string id, CancellationToken cancellationToken) =>
        context.Projects.AsNoTracking().SingleOrDefaultAsync(project => project.OrganisationId == organisationId && project.Id == id, cancellationToken);

    public async Task<bool> TryCreateAsync(Project project, CancellationToken cancellationToken)
    {
        context.Projects.Add(project);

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
            context.Entry(project).State = EntityState.Detached;
        }
    }

    public async Task<bool> TryUpdateAsync(Project project, CancellationToken cancellationToken)
    {
        var existing = await context.Projects.FindAsync([project.OrganisationId, project.Id], cancellationToken);

        if (existing is null)
        {
            return false;
        }

        existing.AzureDevOpsProjectName = project.AzureDevOpsProjectName;
        await context.SaveChangesAsync(cancellationToken);
        context.Entry(existing).State = EntityState.Detached;

        return true;
    }

    public async Task<bool> TryDeleteAsync(string organisationId, string id, CancellationToken cancellationToken)
    {
        var existing = await context.Projects.FindAsync([organisationId, id], cancellationToken);

        if (existing is null)
        {
            return false;
        }

        context.Projects.Remove(existing);
        await context.SaveChangesAsync(cancellationToken);

        return true;
    }
}
