using System.Net;
using Microsoft.Azure.Cosmos;
using Microsoft.EntityFrameworkCore;
using Services.Database;
using Shared.Interfaces;
using Shared.Users;

namespace Services.Users;

public sealed class EfAccountUserRepository(DatabaseContext context) : IAccountUserRepository
{
    public Task<List<AccountUser>> ListAsync(CancellationToken cancellationToken) => context.Users.AsNoTracking().ToListAsync(cancellationToken);
    public Task<AccountUser?> FindAsync(string id, CancellationToken cancellationToken) => context.Users.AsNoTracking().SingleOrDefaultAsync(user => user.Id == id, cancellationToken);

    public Task<bool> EmailExistsAsync(string email, string? excludingId, CancellationToken cancellationToken) =>
        context.Users.AsNoTracking().AnyAsync(user => user.Email.ToLower() == email.ToLower() && user.Id != excludingId, cancellationToken);

    public async Task<bool> TryCreateAsync(AccountUser user, CancellationToken cancellationToken)
    {
        context.Users.Add(user);

        try
        {
            await context.SaveChangesAsync(cancellationToken);

            return true;
        }
        catch (DbUpdateException exception) when (exception.InnerException is CosmosException { StatusCode: HttpStatusCode.Conflict })
        {
            return false;
        }
        finally
        {
            context.Entry(user).State = EntityState.Detached;
        }
    }

    public async Task<bool> TryUpdateAsync(AccountUser user, CancellationToken cancellationToken)
    {
        var existing = await context.Users.FindAsync([user.Id], cancellationToken);

        if (existing is null)
        {
            return false;
        }

        existing.Email = user.Email;
        existing.OrganisationId = user.OrganisationId;

        if (!string.IsNullOrWhiteSpace(user.GitHubUsername))
        {
            existing.GitHubUsername = user.GitHubUsername;
        }

        user.GitHubUsername = existing.GitHubUsername;
        await context.SaveChangesAsync(cancellationToken);
        context.Entry(existing).State = EntityState.Detached;

        return true;
    }

    public async Task<bool> TryDeleteAsync(string id, CancellationToken cancellationToken)
    {
        var existing = await context.Users.FindAsync([id], cancellationToken);

        if (existing is null)
        {
            return false;
        }

        context.Users.Remove(existing);
        await context.SaveChangesAsync(cancellationToken);

        return true;
    }
}
