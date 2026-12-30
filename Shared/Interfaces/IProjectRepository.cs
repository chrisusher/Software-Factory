using Shared.Projects;

namespace Shared.Interfaces;

public interface IProjectRepository
{
    Task<List<Project>> ListAsync(CancellationToken cancellationToken);
    Task<Project?> FindAsync(string id, CancellationToken cancellationToken);
    Task<bool> TryCreateAsync(Project project, CancellationToken cancellationToken);
    Task<bool> TryUpdateAsync(Project project, CancellationToken cancellationToken);
    Task<bool> TryDeleteAsync(string id, CancellationToken cancellationToken);
}
