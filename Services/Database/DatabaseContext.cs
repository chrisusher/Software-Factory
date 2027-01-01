using Microsoft.EntityFrameworkCore;
using Services.Authentication;
using Services.WorkItems;
using Shared.Agents;
using Shared.Factories;
using Shared.Organisations;
using Shared.Projects;
using Shared.Repos;
using Shared.Users;

namespace Services.Database;

public class DatabaseContext : DbContext
{
    public DatabaseContext()
    {
    }

    public DatabaseContext(DbContextOptions<DatabaseContext> options) : base(options)
    {
    }

    public DbSet<AgentDefinition> AgentDefinitions => Set<AgentDefinition>();
    public DbSet<Agent> Agents => Set<Agent>();
    public DbSet<DeviceLoginSession> DeviceSessions => Set<DeviceLoginSession>();
    public DbSet<Factory> Factories => Set<Factory>();
    public DbSet<Organisation> Organisations => Set<Organisation>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<Repo> Repos => Set<Repo>();
    public DbSet<LoginToken> Tokens => Set<LoginToken>();
    public DbSet<AccountUser> Users => Set<AccountUser>();
    public DbSet<WorkItemClaim> WorkItemClaims => Set<WorkItemClaim>();
    public DbSet<WorkItemProvider> WorkItemProviders => Set<WorkItemProvider>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        var agent = modelBuilder.Entity<AgentDefinition>();
        agent.ToContainer("AgentDefinitions");
        agent.HasNoDiscriminator();
        agent.HasKey(x => x.Id);
        agent.HasPartitionKey(x => x.Id);
        agent.Property(x => x.Id).ToJsonProperty("id");
        agent.Property(x => x.Description).ToJsonProperty("description");
        agent.Ignore(x => x.Instructions);
        agent.Property(x => x.WorkspaceAccessMode).ToJsonProperty("workspaceAccessMode");
        agent.PrimitiveCollection(x => x.AllowedHandoffTargets).ToJsonProperty("allowedHandoffTargets");

        var factoryAgent = modelBuilder.Entity<Agent>();
        factoryAgent.ToContainer("Agents");
        factoryAgent.HasNoDiscriminator();
        factoryAgent.HasKey(x => new
        {
            x.FactoryId,
            x.Id
        });
        factoryAgent.HasPartitionKey(x => x.FactoryId);
        factoryAgent.Property(x => x.Id).ToJsonProperty("id");
        factoryAgent.Property(x => x.Kind).HasConversion<string>();

        var session = modelBuilder.Entity<DeviceLoginSession>();
        session.ToContainer("DeviceSessions");
        session.HasNoDiscriminator();
        session.HasKey(x => x.Id);
        session.HasPartitionKey(x => x.Id);
        session.HasDefaultTimeToLive(600);
        session.Property(x => x.TimeToLiveSeconds).ToJsonProperty("ttl");
        session.Property(x => x.ETag).IsETagConcurrency();

        var factory = modelBuilder.Entity<Factory>();
        factory.ToContainer("Factories");
        factory.HasNoDiscriminator();
        factory.HasKey(x => new
        {
            x.ProjectId,
            x.Id
        });
        factory.HasPartitionKey(x => x.ProjectId);
        factory.Property(x => x.Id).ToJsonProperty("id");

        var organisation = modelBuilder.Entity<Organisation>();
        organisation.ToContainer("Organisations");
        organisation.HasNoDiscriminator();
        organisation.HasKey(x => x.Id);
        organisation.HasPartitionKey(x => x.Id);
        organisation.Property(x => x.Id).ToJsonProperty("id");

        var project = modelBuilder.Entity<Project>();
        project.ToContainer("Projects");
        project.HasNoDiscriminator();
        project.HasKey(x => new
        {
            x.OrganisationId,
            x.Id
        });
        project.HasPartitionKey(x => x.OrganisationId);
        project.Property(x => x.Id).ToJsonProperty("id");

        var repo = modelBuilder.Entity<Repo>();
        repo.ToContainer("Repos");
        repo.HasNoDiscriminator();
        repo.HasKey(x => new
        {
            x.ProjectId,
            x.Id
        });
        repo.HasPartitionKey(x => x.ProjectId);
        repo.Property(x => x.Id).ToJsonProperty("id");
        repo.Property(x => x.Provider).HasConversion<string>();

        var token = modelBuilder.Entity<LoginToken>();
        token.ToContainer("Tokens");
        token.HasNoDiscriminator();
        token.HasKey(x => new
        {
            x.Id,
            x.UserId
        });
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
        user.Property(x => x.Id).ToJsonProperty("id");

        var claim = modelBuilder.Entity<WorkItemClaim>();
        claim.ToContainer("WorkItemClaims");
        claim.HasNoDiscriminator();
        claim.HasKey(x => new
        {
            x.Id,
            x.ProviderId
        });
        claim.HasPartitionKey(x => x.ProviderId);
        claim.Property(x => x.ProviderId).ToJsonProperty("providerId");

        var provider = modelBuilder.Entity<WorkItemProvider>();
        provider.ToContainer("WorkItemProviders");
        provider.HasNoDiscriminator();
        provider.HasKey(x => x.Id);
        provider.HasPartitionKey(x => x.Id);

    }
}
