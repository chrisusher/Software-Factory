namespace Shared.Enums;

public enum CliRequestOperation
{
    Create,
    List,
    Read,
    Update,
    Delete
}

public enum CliRequestResource
{
    Repo,
    Project,
    Factory,
    Organisation,
    User,
    FactoryAgent
}
