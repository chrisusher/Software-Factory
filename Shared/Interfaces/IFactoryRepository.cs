using Shared.Factories;

namespace Shared.Interfaces;

public interface IFactoryRepository
{
    Task<List<Factory>> ListAsync(string projectId, CancellationToken cancellationToken);
    Task<Factory?> FindAsync(string organisationId, string projectId, string id, CancellationToken cancellationToken);
    Task<Factory?> FindByIdAsync(string id, CancellationToken cancellationToken);
    Task<bool> TryCreateAsync(Factory factory, CancellationToken cancellationToken);
    Task<bool> TryUpdateAsync(Factory factory, CancellationToken cancellationToken);
    Task<bool> TryDeleteAsync(string organisationId, string projectId, string id, CancellationToken cancellationToken);
}
