using System.Text.RegularExpressions;
using AppHost;
using Aspire.Hosting;
using NUnit.Framework;

namespace Tests;

[TestFixture]
public sealed class DeviceLoginProvisioningTests
{
    [Test]
    public void AddContainers_CosmosDatabase_CreatesPartitionedContainersAndConfiguresExpiry()
    {
        var builder = DistributedApplication.CreateBuilder([]);
        var cosmos = builder.AddAzureCosmosDB("cosmos");
        var database = cosmos.AddCosmosDatabase("database", "AI-Factory");
        DeviceLoginResources.AddContainers(cosmos, database);

        var template = cosmos.Resource.GetBicepTemplateString();
        var tokens = Regex.Match(template, @"(?ms)^resource tokens\s.*?(?=^resource\s|^output\s|\z)").Value;
        var sessions = Regex.Match(template, @"(?ms)^resource device_sessions\s.*?(?=^resource\s|^output\s|\z)").Value;
        var providers = Regex.Match(template, @"(?ms)^resource work_item_providers\s.*?(?=^resource\s|^output\s|\z)").Value;
        var claims = Regex.Match(template, @"(?ms)^resource work_item_claims\s.*?(?=^resource\s|^output\s|\z)").Value;
        var agents = Regex.Match(template, @"(?ms)^resource agent_definitions\s.*?(?=^resource\s|^output\s|\z)").Value;
        var factoryAgents = Regex.Match(template, @"(?ms)^resource agents\s.*?(?=^resource\s|^output\s|\z)").Value;
        var users = Regex.Match(template, @"(?ms)^resource users\s.*?(?=^resource\s|^output\s|\z)").Value;
        var organisations = Regex.Match(template, @"(?ms)^resource organisations\s.*?(?=^resource\s|^output\s|\z)").Value;
        var projects = Regex.Match(template, @"(?ms)^resource projects\s.*?(?=^resource\s|^output\s|\z)").Value;
        var factories = Regex.Match(template, @"(?ms)^resource factories\s.*?(?=^resource\s|^output\s|\z)").Value;
        var repos = Regex.Match(template, @"(?ms)^resource repos\s.*?(?=^resource\s|^output\s|\z)").Value;
        Assert.Multiple(() =>
        {
            Assert.That(users, Does.Contain("'Users'"));
            Assert.That(users, Does.Contain("'/id'"));
            Assert.That(tokens, Does.Contain("'Tokens'"));
            Assert.That(tokens, Does.Contain("'/userId'"));
            Assert.That(tokens, Does.Contain("defaultTtl: 14400"));
            Assert.That(sessions, Does.Contain("'DeviceSessions'"));
            Assert.That(sessions, Does.Contain("'/id'"));
            Assert.That(sessions, Does.Contain("defaultTtl: 600"));
            Assert.That(providers, Does.Contain("'WorkItemProviders'"));
            Assert.That(providers, Does.Contain("'/id'"));
            Assert.That(claims, Does.Contain("'WorkItemClaims'"));
            Assert.That(claims, Does.Contain("'/providerId'"));
            Assert.That(agents, Does.Contain("'AgentDefinitions'"));
            Assert.That(agents, Does.Contain("'/id'"));
            Assert.That(factoryAgents, Does.Contain("'Agents'"));
            Assert.That(factoryAgents, Does.Contain("'/FactoryId'"));
            Assert.That(organisations, Does.Contain("'Organisations'"));
            Assert.That(organisations, Does.Contain("'/id'"));
            Assert.That(projects, Does.Contain("'Projects'"));
            Assert.That(projects, Does.Contain("'/OrganisationId'"));
            Assert.That(factories, Does.Contain("'Factories'"));
            Assert.That(factories, Does.Contain("'/ProjectId'"));
            Assert.That(repos, Does.Contain("'Repos'"));
            Assert.That(repos, Does.Contain("'/ProjectId'"));
        });
    }
}
