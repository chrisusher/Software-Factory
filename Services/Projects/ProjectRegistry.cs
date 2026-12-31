using Shared.Interfaces;
using Shared.Projects;

namespace Services.Projects;

public sealed class ProjectRegistry(IProjectRepository projects, IOrganisationRepository organisations)
{
    public Task<List<Project>> ListAsync(CancellationToken cancellationToken) => projects.ListAsync(cancellationToken);

    public Task<Project?> FindAsync(string organisationId, string id, CancellationToken cancellationToken) =>
        projects.FindAsync(organisationId, id, cancellationToken);

    public async Task<bool> TryCreateAsync(Project? project, CancellationToken cancellationToken)
    {
        if (project is null)
        {
            return false;
        }

        project.Id = Guid.NewGuid().ToString("N");

        if (!IsValid(project) || await organisations.FindAsync(project.OrganisationId, cancellationToken) is null)
        {
            return false;
        }

        return await projects.TryCreateAsync(project, cancellationToken);
    }

    public async Task<bool?> TryUpdateAsync(string organisationId, string id, Project? project, CancellationToken cancellationToken)
    {
        if (!IsValid(project) || project!.OrganisationId != organisationId || project.Id != id ||
            await organisations.FindAsync(project.OrganisationId, cancellationToken) is null)
        {
            return null;
        }

        return await projects.TryUpdateAsync(project, cancellationToken);
    }

    public Task<bool> TryDeleteAsync(string organisationId, string id, CancellationToken cancellationToken) =>
        projects.TryDeleteAsync(organisationId, id, cancellationToken);

    private static bool IsValid(Project? project) => project is not null &&
        !string.IsNullOrWhiteSpace(project.OrganisationId) &&
        !string.IsNullOrWhiteSpace(project.AzureDevOpsProjectName);

}
