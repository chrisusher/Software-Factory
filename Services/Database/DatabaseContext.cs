using Microsoft.EntityFrameworkCore;
using Services.Authentication;
using Services.WorkItems;

namespace Services.Database;

public class DatabaseContext : DbContext
{
    public DatabaseContext()
    {
    }

    public DatabaseContext(DbContextOptions<DatabaseContext> options) : base(options)
    {
    }

    public DbSet<DeviceLoginSession> DeviceSessions => Set<DeviceLoginSession>();
    public DbSet<LoginToken> Tokens => Set<LoginToken>();
    public DbSet<AccountUser> Users => Set<AccountUser>();
    public DbSet<WorkItemProvider> WorkItemProviders => Set<WorkItemProvider>();
    public DbSet<WorkItemClaim> WorkItemClaims => Set<WorkItemClaim>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        var session = modelBuilder.Entity<DeviceLoginSession>();
        session.ToContainer("DeviceSessions");
        session.HasNoDiscriminator();
        session.HasKey(x => x.Id);
        session.HasPartitionKey(x => x.Id);
        session.HasDefaultTimeToLive(600);
        session.Property(x => x.TimeToLiveSeconds).ToJsonProperty("ttl");
        session.Property(x => x.ETag).IsETagConcurrency();

        var token = modelBuilder.Entity<LoginToken>();
        token.ToContainer("Tokens");
        token.HasNoDiscriminator();
        token.HasKey(x => new { x.Id, x.UserId });
        token.HasPartitionKey(x => x.UserId);
        token.HasDefaultTimeToLive(14_400);
        token.Property(x => x.Id).ToJsonProperty("id");
        token.Property(x => x.UserId).ToJsonProperty("userId");
        token.Property(x => x.TimeToLiveSeconds).ToJsonProperty("ttl");

        var user = modelBuilder.Entity<AccountUser>();
        user.ToContainer("Users");
        user.HasNoDiscriminator();
        user.HasKey(x => x.Id);
        user.HasPartitionKey(x => x.Id);

        var provider = modelBuilder.Entity<WorkItemProvider>();
        provider.ToContainer("WorkItemProviders");
        provider.HasNoDiscriminator();
        provider.HasKey(x => x.Id);
        provider.HasPartitionKey(x => x.Id);

        var claim = modelBuilder.Entity<WorkItemClaim>();
        claim.ToContainer("WorkItemClaims");
        claim.HasNoDiscriminator();
        claim.HasKey(x => new { x.Id, x.ProviderId });
        claim.HasPartitionKey(x => x.ProviderId);
        claim.Property(x => x.ProviderId).ToJsonProperty("providerId");
    }
}
