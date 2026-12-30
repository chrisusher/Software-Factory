using Shared.Users;

namespace Shared.Interfaces;

public interface IAccountUserRepository
{
    Task<List<AccountUser>> ListAsync(CancellationToken cancellationToken);
    Task<AccountUser?> FindAsync(string id, CancellationToken cancellationToken);
    Task<bool> EmailExistsAsync(string email, string? excludingId, CancellationToken cancellationToken);
    Task<bool> TryCreateAsync(AccountUser user, CancellationToken cancellationToken);
    Task<bool> TryUpdateAsync(AccountUser user, CancellationToken cancellationToken);
    Task<bool> TryDeleteAsync(string id, CancellationToken cancellationToken);
}
