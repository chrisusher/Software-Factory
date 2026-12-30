using Shared.Users;
namespace Services.Authentication;

public interface IDeviceLoginRepository
{
    Task<AccountUser?> FindUserByEmailAsync(string email, CancellationToken cancellationToken);
    Task<bool> CreateSessionAsync(DeviceLoginSession session, CancellationToken cancellationToken);
    Task<DeviceLoginSession?> FindSessionAsync(string id, CancellationToken cancellationToken);
    Task<bool> ApproveSessionAsync(DeviceLoginSession session, CancellationToken cancellationToken);
    Task EnsureTokenAsync(LoginToken token, CancellationToken cancellationToken);
}
