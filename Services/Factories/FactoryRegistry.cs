using System.Text.RegularExpressions;
using Shared.Factories;
using Shared.Interfaces;

namespace Services.Factories;

public sealed partial class FactoryRegistry(IFactoryRepository factories, IProjectRepository projects)
{
    public Task<List<Factory>> ListAsync(string projectId, CancellationToken cancellationToken) => factories.ListAsync(projectId, cancellationToken);

    public Task<Factory?> FindAsync(string organisationId, string projectId, string id, CancellationToken cancellationToken) =>
        factories.FindAsync(organisationId, projectId, id, cancellationToken);

    public Task<bool> IdExistsAsync(string id, CancellationToken cancellationToken) => factories.IdExistsAsync(id, cancellationToken);

    public async Task<bool> TryCreateAsync(Factory? factory, CancellationToken cancellationToken)
    {
        if (factory is null)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(factory.Id))
        {
            factory.Id = Guid.NewGuid().ToString("N");
        }

        if (!IsValid(factory) || await projects.FindAsync(factory.OrganisationId, factory.ProjectId, cancellationToken) is null)
        {
            return false;
        }

        if (await factories.IdExistsAsync(factory.Id, cancellationToken))
        {
            return false;
        }

        return await factories.TryCreateAsync(factory, cancellationToken);
    }

    public async Task<bool?> TryUpdateAsync(string organisationId, string projectId, string id, Factory? factory, CancellationToken cancellationToken)
    {
        if (!IsValid(factory) || factory!.OrganisationId != organisationId || factory.ProjectId != projectId || factory.Id != id ||
            await projects.FindAsync(factory.OrganisationId, factory.ProjectId, cancellationToken) is null)
        {
            return null;
        }

        return await factories.TryUpdateAsync(factory, cancellationToken);
    }

    public Task<bool> TryDeleteAsync(string organisationId, string projectId, string id, CancellationToken cancellationToken) =>
        factories.TryDeleteAsync(organisationId, projectId, id, cancellationToken);

    private static bool IsValid(Factory? factory) => factory is not null &&
        factory.Id is not null && FactoryIdPattern().IsMatch(factory.Id) &&
        !string.IsNullOrWhiteSpace(factory.OrganisationId) &&
        !string.IsNullOrWhiteSpace(factory.ProjectId) &&
        !string.IsNullOrWhiteSpace(factory.Name);

    [GeneratedRegex(@"\A[a-zA-Z0-9][a-zA-Z0-9-]{0,63}\z")]
    private static partial Regex FactoryIdPattern();
}
