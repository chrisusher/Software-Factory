using System.Text.RegularExpressions;
using Shared.Agents;
using Shared.Enums;
using Shared.Factories;
using Shared.Interfaces;

namespace Services.Factories;

public sealed partial class FactoryRegistry(IFactoryRepository factories, IProjectRepository projects, IAgentRepository agents)
{
    public Task<List<Factory>> ListAsync(string projectId, CancellationToken cancellationToken) => factories.ListAsync(projectId, cancellationToken);

    public async Task<Factory?> FindAsync(string projectId, string id, CancellationToken cancellationToken)
    {
        var project = await projects.FindByIdAsync(projectId, cancellationToken);

        return project is null ? null : await factories.FindAsync(project.OrganisationId, projectId, id, cancellationToken);
    }

    public async Task<bool> TryCreateAsync(Factory? factory, CancellationToken cancellationToken)
    {
        if (factory is null)
        {
            return false;
        }

        factory.Id = Guid.NewGuid().ToString("N");

        if (!IsValid(factory) || await projects.FindAsync(factory.OrganisationId, factory.ProjectId, cancellationToken) is null)
        {
            return false;
        }

        if (!await factories.TryCreateAsync(factory, cancellationToken))
        {
            return false;
        }

        var initialAgents = new[]
        {
            new Agent
            {
                FactoryId = factory.Id,
                Name = "Cosmos",
                Kind = AgentKind.Cosmos
            },
            new Agent
            {
                FactoryId = factory.Id,
                Name = "Blob Storage",
                Kind = AgentKind.BlobStorage
            }
        };
        var createdAgents = new List<Agent>();

        foreach (var agent in initialAgents)
        {
            agent.Id = Guid.NewGuid().ToString("N");

            if (await agents.TryCreateAsync(agent, cancellationToken))
            {
                createdAgents.Add(agent);
                continue;
            }

            foreach (var createdAgent in createdAgents)
            {
                await agents.TryDeleteAsync(factory.Id, createdAgent.Id, CancellationToken.None);
            }

            await factories.TryDeleteAsync(factory.OrganisationId, factory.ProjectId, factory.Id, CancellationToken.None);

            return false;
        }

        return true;
    }

    public async Task<bool?> TryUpdateAsync(string projectId, string id, Factory? factory, CancellationToken cancellationToken)
    {
        if (factory is null || factory.Id != id || factory.OrganisationId is null || factory.ProjectId is null ||
            !FactoryIdPattern().IsMatch(factory.Id) || string.IsNullOrWhiteSpace(factory.Name))
        {
            return null;
        }

        var project = await projects.FindByIdAsync(projectId, cancellationToken);

        if (project is null)
        {
            return false;
        }

        if ((!string.IsNullOrWhiteSpace(factory.OrganisationId) && factory.OrganisationId != project.OrganisationId) ||
            (!string.IsNullOrWhiteSpace(factory.ProjectId) && factory.ProjectId != projectId))
        {
            return null;
        }

        factory.OrganisationId = project.OrganisationId;
        factory.ProjectId = projectId;

        return await factories.TryUpdateAsync(factory, cancellationToken);
    }

    public async Task<bool> TryDeleteAsync(string projectId, string id, CancellationToken cancellationToken)
    {
        var project = await projects.FindByIdAsync(projectId, cancellationToken);

        return project is not null && await factories.TryDeleteAsync(project.OrganisationId, projectId, id, cancellationToken);
    }

    private static bool IsValid(Factory? factory) => factory is not null &&
        factory.Id is not null && FactoryIdPattern().IsMatch(factory.Id) &&
        !string.IsNullOrWhiteSpace(factory.OrganisationId) &&
        !string.IsNullOrWhiteSpace(factory.ProjectId) &&
        !string.IsNullOrWhiteSpace(factory.Name);

    [GeneratedRegex(@"\A[a-zA-Z0-9][a-zA-Z0-9-]{0,63}\z")]
    private static partial Regex FactoryIdPattern();
}
