namespace Shared.Enums;

public enum CliRequestOperation
{
    Create = 0,
    List = 1,
    Read = 2,
    Update = 3,
    Delete = 4
}

public enum CliRequestResource
{
    Repo = 0,
    Project = 1,
    Factory = 2,
    Organisation = 3,
    User = 4,
    FactoryAgent = 5,
    Memory = 6
}
