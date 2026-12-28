using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Azure.Cosmos;
using Microsoft.EntityFrameworkCore;
using Services.Database;

namespace Services.WorkItems;

public interface IWorkItemClaimRepository
{
    Task<bool> TryClaimAsync(WorkItemReference item, CancellationToken cancellationToken);
}

public sealed record WorkItemReference(string Provider, string Organization, string Project, string Id, string? TriggerId = null, string? Agent = null);

public sealed class WorkItemClaim
{
    public string Id { get; set; } = string.Empty;
    public string ProviderId { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt
    {
        get; set;
    }
}

public sealed class EfWorkItemClaimRepository(DatabaseContext context) : IWorkItemClaimRepository
{
    public async Task<bool> TryClaimAsync(WorkItemReference item, CancellationToken cancellationToken)
    {
        var key = item.TriggerId is null
            ? JsonSerializer.Serialize(new[] { item.Provider.ToLowerInvariant(), item.Organization.ToLowerInvariant(), item.Project.ToLowerInvariant(), item.Id })
            : JsonSerializer.Serialize(new[] { item.Provider.ToLowerInvariant(), item.Organization.ToLowerInvariant(), item.Project.ToLowerInvariant(), item.Id, item.TriggerId });
        var claim = new WorkItemClaim
        {
            Id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))),
            ProviderId = item.Provider.ToLowerInvariant(),
            CreatedAt = DateTimeOffset.UtcNow
        };
        context.WorkItemClaims.Add(claim);

        try
        {
            await context.SaveChangesAsync(cancellationToken);

            return true;
        }
        catch (Exception ex) when (IsConflict(ex))
        {
            return false;
        }
        finally
        {
            context.Entry(claim).State = EntityState.Detached;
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
