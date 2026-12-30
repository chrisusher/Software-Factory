using Shared.Organisations;

namespace Shared.Interfaces;

public interface IOrganisationRepository
{
    Task<List<Organisation>> ListAsync(CancellationToken cancellationToken);
    Task<Organisation?> FindAsync(string id, CancellationToken cancellationToken);
    Task<bool> TryCreateAsync(Organisation organisation, CancellationToken cancellationToken);
    Task<bool> TryUpdateAsync(Organisation organisation, CancellationToken cancellationToken);
    Task<bool> TryDeleteAsync(string id, CancellationToken cancellationToken);
}
