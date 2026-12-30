using System.Net.Mail;
using Shared.Interfaces;
using Shared.Users;

namespace Services.Users;

public sealed class AccountUserRegistry(IAccountUserRepository users, IOrganisationRepository organisations)
{
    public Task<List<AccountUser>> ListAsync(CancellationToken token) => users.ListAsync(token);
    public Task<AccountUser?> FindAsync(string id, CancellationToken token) => users.FindAsync(id, token);

    public async Task<bool?> TryCreateAsync(AccountUser? user, CancellationToken token)
    {
        if (!IsValid(user) || await organisations.FindAsync(user!.OrganisationId, token) is null)
            return null;

        return await users.TryCreateAsync(user, token);
    }

    public async Task<bool?> TryUpdateAsync(string id, AccountUser? user, CancellationToken token)
    {
        if (!IsValid(user) || user!.Id != id || await organisations.FindAsync(user.OrganisationId, token) is null)
            return null;

        return await users.TryUpdateAsync(user, token);
    }

    public Task<bool> TryDeleteAsync(string id, CancellationToken token) => users.TryDeleteAsync(id, token);

    private static bool IsValid(AccountUser? user) => user is not null && !string.IsNullOrWhiteSpace(user.Id) &&
        !string.IsNullOrWhiteSpace(user.OrganisationId) && MailAddress.TryCreate(user.Email, out var address) &&
        address.Address.Equals(user.Email, StringComparison.OrdinalIgnoreCase);
}
