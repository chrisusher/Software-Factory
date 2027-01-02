# AI-Factory

## Prerequisites

Install the .NET 11 SDK and Azure Functions Core Tools v4 (a current release with .NET 11 support). The repository's `global.json` pins both the SDK baseline and the Functions MSBuild SDK, including for the generated extension project. Aspire and its local resources may require additional tooling such as Docker.

Restore and build from the repository root. The CI workflow runs these commands with the SDK selected by `global.json`:

```sh
dotnet restore AI-Factory.slnx
dotnet restore API/API.csproj
dotnet build AI-Factory.slnx --configuration Release --no-restore
```

The separate API restore prepares the Azure Functions SDK’s generated extension project before the no-restore build. The solution build also checks that the pinned Functions MSBuild SDK resolves during a clean build. These commands require no Azure credentials. Starting the Functions host locally requires Azure Functions Core Tools and the local settings described below; the full Aspire AppHost also requires Docker and cloud resource configuration.

To run the API directly, configure `API/local.settings.json` with `FUNCTIONS_WORKER_RUNTIME` set to `dotnet-isolated`, `AzureWebJobsStorage`, `ConnectionStrings:Storage`, and `AI_FACTORY_SECRETS_URI`, then run `dotnet run` from the `API` directory (Core Tools must be on `PATH`). The Aspire AppHost can supply resource configuration when running the full application. Do not commit local secrets.

.NET 11 Functions use the isolated worker model. On Azure, use Flex Consumption, Premium, Dedicated, or another supported hosting option; legacy Linux Consumption does not support .NET 10 or later. See the [Functions runtime support matrix](https://learn.microsoft.com/azure/azure-functions/functions-versions) for current plan and version support.

The AppHost uses Aspire 17.0.0; the Blazor and Foundry hosting integrations are preview packages (`17.0.0-preview.1.26567.5`). Running the complete graph requires Docker, Azure Functions Core Tools, an `environment` parameter, and Azure credentials and resource configuration for Cosmos DB, Key Vault, Service Bus, and Foundry.

## C# formatting

C# files use CRLF in the working tree (Git stores normalized LF). The solution includes code fixes for `AT0001` return spacing, `AT0002` control-statement spacing, and `AT0003` object initializer layout. Initializer braces and members use separate, indented lines, including nested anonymous types. After restoring packages, build the code fixes in the default Debug configuration so `dotnet format` can load them, then check formatting without changing files:

```sh
dotnet build Formatting.CodeFixes/AI-Factory.Formatting.CodeFixes.csproj --no-restore
dotnet format whitespace AI-Factory.slnx --verify-no-changes --no-restore
dotnet format analyzers AI-Factory.slnx --diagnostics AT0001 AT0002 AT0003 --severity info --verify-no-changes --no-restore
```

Run the same commands without `--verify-no-changes` to apply available fixes.

## Tests

The NUnit suite runs the Cosmos DB emulator integration tests by default and requires Docker. To skip them when Docker is unavailable, set `AIFACTORY_RUN_COSMOS_TESTS=0`. See [Cosmos integration tests](Docs/cosmos-integration-tests.md).

## CLI

The CLI project builds an `aifactory` executable. Run `aifactory login user@example.com` to start a device login. See [device login setup](Docs/device-login.md) for configuration and account requirements.

For Azure DevOps work item investigations, see [work item investigation setup](Docs/work-item-investigation.md).

For project relationships and persistence boundaries, see [entity relationships](Docs/entity-relationships.md). For project memory routes and Blob layout, see [project memories](Docs/project-memories.md).
