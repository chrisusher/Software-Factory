using Aspire.Hosting.Azure;
using Azure.Provisioning;
using Azure.Provisioning.CosmosDB;

namespace AppHost;

public static class DeviceLoginResources
{
    public static void AddContainers(
        IResourceBuilder<AzureCosmosDBResource> cosmosDb,
        IResourceBuilder<AzureCosmosDBDatabaseResource> database)
    {
        database.AddContainer("agent-definitions", "/id", "AgentDefinitions");
        database.AddContainer("agents", "/FactoryId", "Agents");
        database.AddContainer("device-sessions", "/id", "DeviceSessions");
        database.AddContainer("factories", "/ProjectId", "Factories");
        database.AddContainer("organisations", "/id", "Organisations");
        database.AddContainer("projects", "/OrganisationId", "Projects");
        database.AddContainer("repos", "/ProjectId", "Repos");
        database.AddContainer("tokens", "/userId", "Tokens");
        database.AddContainer("users", "/id", "Users");
        database.AddContainer("work-item-claims", "/providerId", "WorkItemClaims");
        database.AddContainer("work-item-providers", "/id", "WorkItemProviders");

        cosmosDb.ConfigureInfrastructure(infrastructure =>
        {
            var containers = infrastructure.GetProvisionableResources().OfType<CosmosDBSqlContainer>().ToArray();

            containers.Single(c => c.BicepIdentifier == Infrastructure.NormalizeBicepIdentifier("device-sessions"))
                .Resource.DefaultTtl = 600;

            containers.Single(c => c.BicepIdentifier == Infrastructure.NormalizeBicepIdentifier("tokens"))
                .Resource.DefaultTtl = 14_400;
        });
    }
}
