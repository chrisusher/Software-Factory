using Shared.Users;
using System.Net;
using Microsoft.Azure.Cosmos;
using Microsoft.EntityFrameworkCore;
using Services.Database;

namespace Services.Authentication;

public sealed class EfDeviceLoginRepository(DatabaseContext context) : IDeviceLoginRepository
{
    public async Task<AccountUser?> FindUserByEmailAsync(string email, CancellationToken cancellationToken)
    {
        var normalizedEmail = email.ToLowerInvariant();
        var matches = await context.Users.AsNoTracking()
            .Where(user => user.Email.ToLower() == normalizedEmail)
            .Take(2)
            .ToListAsync(cancellationToken);

        if (matches.Count > 1)
        {
            throw new InvalidOperationException("Multiple accounts have the same email address.");
        }

        return matches.SingleOrDefault();
    }

    public async Task<bool> CreateSessionAsync(DeviceLoginSession session, CancellationToken cancellationToken)
    {
        context.DeviceSessions.Add(session);

        try
        {
            await context.SaveChangesAsync(cancellationToken);

            return true;
        }
        catch (Exception exception) when (IsConflict(exception))
        {
            return false;
        }
        finally
        {
            context.Entry(session).State = EntityState.Detached;
        }
    }

    public Task<DeviceLoginSession?> FindSessionAsync(string id, CancellationToken cancellationToken) =>
        context.DeviceSessions.AsNoTracking().SingleOrDefaultAsync(session => session.Id == id, cancellationToken);

    public async Task<bool> ApproveSessionAsync(DeviceLoginSession session, CancellationToken cancellationToken)
    {
        context.DeviceSessions.Attach(session);
        context.Entry(session).Property(x => x.ApprovedAt).IsModified = true;

        try
        {
            await context.SaveChangesAsync(cancellationToken);

            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
        finally
        {
            context.Entry(session).State = EntityState.Detached;
        }
    }

    public async Task EnsureTokenAsync(LoginToken token, CancellationToken cancellationToken)
    {
        var exists = await context.Tokens.AsNoTracking()
            .AnyAsync(existing => existing.Id == token.Id && existing.UserId == token.UserId, cancellationToken);

        if (exists)
        {
            return;
        }

        context.Tokens.Add(token);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception) when (IsConflict(exception))
        {
            // Another request inserted this token. Do not update it or extend its TTL.
        }
        finally
        {
            context.Entry(token).State = EntityState.Detached;
        }
    }

    private static bool IsConflict(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is CosmosException { StatusCode: HttpStatusCode.Conflict })
            {
                return true;
            }
        }

        return false;
    }
}
