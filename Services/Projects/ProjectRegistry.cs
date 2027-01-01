using Shared.Interfaces;
using Shared.Identifiers;
using Shared.Projects;

namespace Services.Projects;

public sealed class ProjectRegistry(IProjectRepository projects, IOrganisationRepository organisations)
{
    public Task<List<Project>> ListAsync(CancellationToken cancellationToken) => projects.ListAsync(cancellationToken);

    public Task<Project?> FindAsync(string id, CancellationToken cancellationToken) =>
        projects.FindByIdAsync(id, cancellationToken);

    public async Task<bool> TryCreateAsync(Project? project, CancellationToken cancellationToken)
    {
        if (project is null)
        {
            return false;
        }

        project.Id = EntityIds.Create();

        if (!IsValid(project) || await organisations.FindAsync(project.OrganisationId, cancellationToken) is null)
        {
            return false;
        }

        return await projects.TryCreateAsync(project, cancellationToken);
    }

    public async Task<bool?> TryUpdateAsync(string id, Project? project, CancellationToken cancellationToken)
    {
        if (project is null || project.Id != id || project.OrganisationId is null ||
            string.IsNullOrWhiteSpace(project.AzureDevOpsProjectName))
        {
            return null;
        }

        var existing = await projects.FindByIdAsync(id, cancellationToken);

        if (existing is null)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(project.OrganisationId) && project.OrganisationId != existing.OrganisationId)
        {
            return null;
        }

        project.OrganisationId = existing.OrganisationId;

        return await projects.TryUpdateAsync(project, cancellationToken);
    }

    public async Task<bool> TryDeleteAsync(string id, CancellationToken cancellationToken)
    {
        var existing = await projects.FindByIdAsync(id, cancellationToken);

        return existing is not null && await projects.TryDeleteAsync(existing.OrganisationId, id, cancellationToken);
    }

    private static bool IsValid(Project? project) => project is not null &&
        !string.IsNullOrWhiteSpace(project.OrganisationId) &&
        !string.IsNullOrWhiteSpace(project.AzureDevOpsProjectName);

}
