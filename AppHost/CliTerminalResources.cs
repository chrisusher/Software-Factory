using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Dotnet;

namespace AppHost;

public static class CliTerminalResources
{
    public static IResourceBuilder<DotnetProjectResource> Add(
        IDistributedApplicationBuilder builder, EndpointReference apiEndpoint)
    {
#pragma warning disable ASPIRETERMINAL001 // Aspire terminal support is experimental.
        return builder.AddDotnetProject("cli", "../CLI/CLI.csproj")
            .WithTerminal()
            .WithEnvironment("AIFACTORY_API_URL", apiEndpoint);
#pragma warning restore ASPIRETERMINAL001
    }
}
