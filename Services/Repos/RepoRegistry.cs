using Shared.Enums;
using Shared.Interfaces;
using Shared.Identifiers;
using Shared.Repos;

namespace Services.Repos;

public sealed class RepoRegistry(IRepoRepository repos, IProjectRepository projects)
{
    public Task<List<Repo>> ListAsync(string projectId, CancellationToken cancellationToken) =>
        repos.ListAsync(projectId, cancellationToken);

    public async Task<Repo?> FindAsync(string projectId, string id, CancellationToken cancellationToken) =>
        await projects.FindByIdAsync(projectId, cancellationToken) is null
            ? null
            : await repos.FindAsync(projectId, id, cancellationToken);

    public async Task<bool> TryCreateAsync(string projectId, Repo? repo, CancellationToken cancellationToken)
    {
        if (repo is null || repo.ProjectId is null || repo.ProjectId != projectId || !IsProviderValid(repo.Provider) ||
            await projects.FindByIdAsync(projectId, cancellationToken) is null)
        {
            return false;
        }

        repo.Id = EntityIds.Create();
        repo.ProjectId = projectId;

        return await repos.TryCreateAsync(repo, cancellationToken);
    }

    public async Task<bool?> TryUpdateAsync(string projectId, string id, Repo? repo, CancellationToken cancellationToken)
    {
        if (repo is null || repo.Id != id || repo.ProjectId is null ||
            (!string.IsNullOrWhiteSpace(repo.ProjectId) && repo.ProjectId != projectId) || !IsProviderValid(repo.Provider))
        {
            return null;
        }

        if (await projects.FindByIdAsync(projectId, cancellationToken) is null)
        {
            return false;
        }

        repo.ProjectId = projectId;

        return await repos.TryUpdateAsync(repo, cancellationToken);
    }

    public async Task<bool> TryDeleteAsync(string projectId, string id, CancellationToken cancellationToken) =>
        await projects.FindByIdAsync(projectId, cancellationToken) is not null &&
        await repos.TryDeleteAsync(projectId, id, cancellationToken);

    private static bool IsProviderValid(RepoProvider provider) => Enum.IsDefined(provider);
}
