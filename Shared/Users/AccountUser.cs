namespace Shared.Users;

public sealed class AccountUser
{
    public string Id { get; init; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string OrganisationId { get; set; } = string.Empty;
    public string? GitHubUsername
    {
        get; set;
    }
}
