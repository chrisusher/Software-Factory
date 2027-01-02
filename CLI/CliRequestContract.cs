using Shared.Enums;

namespace CLI;

internal static class CliRequestContract
{
    public static HttpMethod GetHttpMethod(this CliRequestOperation operation) => operation switch
    {
        CliRequestOperation.Create => HttpMethod.Post,
        CliRequestOperation.List or CliRequestOperation.Read => HttpMethod.Get,
        CliRequestOperation.Update => HttpMethod.Put,
        CliRequestOperation.Delete => HttpMethod.Delete,
        _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, null)
    };

    public static string GetFunctionKeyName(this CliRequestOperation operation, CliRequestResource resource)
    {
        var operationName = operation switch
        {
            CliRequestOperation.Create => "CREATE",
            CliRequestOperation.List => "LIST",
            CliRequestOperation.Read => "READ",
            CliRequestOperation.Update => "UPDATE",
            CliRequestOperation.Delete => "DELETE",
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, null)
        };
        var resourceName = resource switch
        {
            CliRequestResource.Repo => "REPO",
            CliRequestResource.Project => "PROJECT",
            CliRequestResource.Factory => "FACTORY",
            CliRequestResource.Organisation => "ORGANISATION",
            CliRequestResource.User => "USER",
            CliRequestResource.FactoryAgent => "FACTORY_AGENT",
            CliRequestResource.Memory => "MEMORY",
            _ => throw new ArgumentOutOfRangeException(nameof(resource), resource, null)
        };

        return $"AIFACTORY_{operationName}_{resourceName}_KEY";
    }
}
