namespace Shared.Organisations;

public sealed class Organisation
{
    public string Id { get; init; } = string.Empty;
    public string AzureDevOpsOrganisationUrl { get; set; } = string.Empty;
}
