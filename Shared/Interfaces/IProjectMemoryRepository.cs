using Shared.Projects;

namespace Shared.Interfaces;

public interface IProjectMemoryRepository
{
    Task<List<ProjectMemory>> ListAsync(string projectId, CancellationToken cancellationToken);
    Task<ProjectMemory?> FindAsync(string projectId, string memoryId, CancellationToken cancellationToken);
    Task<bool> TryCreateAsync(ProjectMemory memory, CancellationToken cancellationToken);
}
