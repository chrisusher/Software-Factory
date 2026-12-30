using System.Text.RegularExpressions;
using Shared.Interfaces;
using Shared.Organisations;

namespace Services.Organisations;

public sealed partial class OrganisationRegistry(IOrganisationRepository repository)
{
    public Task<List<Organisation>> ListAsync(CancellationToken cancellationToken) => repository.ListAsync(cancellationToken);

    public Task<Organisation?> FindAsync(string id, CancellationToken cancellationToken) => repository.FindAsync(id, cancellationToken);

    public async Task<bool> TryCreateAsync(Organisation? organisation, CancellationToken cancellationToken)
    {
        if (!IsValid(organisation))
        {
            return false;
        }

        if (await repository.FindAsync(organisation!.Id, cancellationToken) is not null)
        {
            return false;
        }

        return await repository.TryCreateAsync(organisation, cancellationToken);
    }

    public async Task<bool?> TryUpdateAsync(string id, Organisation? organisation, CancellationToken cancellationToken)
    {
        if (!IsValid(organisation) || organisation!.Id != id)
        {
            return null;
        }

        return await repository.TryUpdateAsync(organisation, cancellationToken);
    }

    public Task<bool> TryDeleteAsync(string id, CancellationToken cancellationToken) => repository.TryDeleteAsync(id, cancellationToken);

    private static bool IsValid(Organisation? organisation) =>
        organisation is not null &&
        organisation.Id is not null &&
        OrganisationIdPattern().IsMatch(organisation.Id) &&
        Uri.TryCreate(organisation.AzureDevOpsOrganisationUrl, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps &&
        uri.Host.Equals("dev.azure.com", StringComparison.OrdinalIgnoreCase) &&
        uri.AbsolutePath.Trim('/').Length > 0 &&
        uri.Query.Length == 0 &&
        uri.Fragment.Length == 0;

    [GeneratedRegex(@"\A[a-zA-Z0-9][a-zA-Z0-9-]{0,63}\z")]
    private static partial Regex OrganisationIdPattern();
}
