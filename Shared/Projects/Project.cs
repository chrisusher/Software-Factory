namespace Shared.Projects;

public sealed class Project
{
    public string Id { get; init; } = string.Empty;
    public string OrganisationId { get; set; } = string.Empty;
    public string AzureDevOpsProjectName { get; set; } = string.Empty;
}
