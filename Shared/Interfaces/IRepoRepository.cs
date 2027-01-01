using Shared.Repos;

namespace Shared.Interfaces;

public interface IRepoRepository
{
    Task<List<Repo>> ListAsync(string projectId, CancellationToken cancellationToken);
    Task<Repo?> FindAsync(string projectId, string id, CancellationToken cancellationToken);
    Task<bool> TryCreateAsync(Repo repo, CancellationToken cancellationToken);
    Task<bool> TryUpdateAsync(Repo repo, CancellationToken cancellationToken);
    Task<bool> TryDeleteAsync(string projectId, string id, CancellationToken cancellationToken);
}
