using AppHost;
using Aspire.Hosting.ApplicationModel;

var builder = DistributedApplication.CreateBuilder(args);

builder.Environment.ApplicationName = "AI-Factory";

var enableFullIntegrations = bool.TryParse(
    builder.Configuration["AI-Factory:EnableFullIntegrations"],
    out var configuredFullIntegrations) && configuredFullIntegrations;

// Azure Functions needs host storage even when the optional cloud integrations are disabled.
var storage = builder.AddAzureStorage("storage")
    .RunAsEmulator(azurite =>
    {
        azurite.WithDataVolume("data");

        azurite.WithBlobPort(10000);
        azurite.WithQueuePort(10001);
        azurite.WithTablePort(10002);

        azurite.WithEndpoint("blob", endpoint => endpoint.IsProxied = false);
        azurite.WithEndpoint("queue", endpoint => endpoint.IsProxied = false);
        azurite.WithEndpoint("table", endpoint => endpoint.IsProxied = false);
    });

var dashboardOtlpEndpoint = builder.Configuration["ASPIRE_DASHBOARD_OTLP_ENDPOINT_URL"];
var otlpProtocol = string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_PROTOCOL"]) ? "grpc" : builder.Configuration["OTEL_EXPORTER_OTLP_PROTOCOL"];

var api = builder.AddAzureFunctionsProject("API", "../API/API.csproj")
    .WaitFor(storage)
    .WithHostStorage(storage)
    .WithEnvironment("AI-Factory__EnableFullIntegrations", enableFullIntegrations.ToString())
    .WithEnvironment("OTEL_EXPORTER_OTLP_ENDPOINT", dashboardOtlpEndpoint)
    .WithEnvironment("OTEL_EXPORTER_OTLP_PROTOCOL", otlpProtocol)
    .WithHttpHealthCheck("/api/health")
    .WithExternalHttpEndpoints();

if (builder.ExecutionContext.IsRunMode)
{
    api.WithEndpoint("http", endpoint => endpoint.Port = 7071);
}

var cli = CliTerminalResources.Add(builder, api.GetEndpoint("http"));

if (enableFullIntegrations)
{
    var environment = builder.AddParameter("environment", false);
    var cache = builder.AddRedis("cache");
    var blobs = storage.AddBlobs("blobs");
    storage.AddQueues("queues");
    storage.AddTables("tables");

    var cosmosDb = builder.AddAzureCosmosDB("cosmosDb")
        .WithAccessKeyAuthentication();
    var database = cosmosDb.AddCosmosDatabase("database", "AI-Factory");
    DeviceLoginResources.AddContainers(cosmosDb, database);

    var keyVault = builder.AddAzureKeyVault("AI-Factory-secrets");

    api.WithEnvironment("ConnectionStrings__Storage", blobs.Resource.ConnectionStringExpression);
    api.WithEnvironment("Database__DatabaseName", database.Resource.DatabaseName);
    api.WithEnvironment("Database__Key", cosmosDb.Resource.AccountKey!);
    api.WithEnvironment("Global__Environment", environment);
    api.WithEnvironment("AI_FACTORY_SECRETS_URI", keyVault.Resource.UriExpression);
    api.WithReference(blobs);
    api.WithReference(cache);
    api.WithReference(keyVault);
    api.WithReference(database);

    var frontend = builder.AddBlazorWasmApp("frontend", "../Web/Web.csproj")
        .WithReference(api)
        .WithEnvironment("ApiBaseUrl", api.GetEndpoint("http"));

    var gateway = builder.AddBlazorGateway("frontend-gateway")
        .WaitFor(api)
        .WithExternalHttpEndpoints()
        .WithHttpHealthCheck("/frontend/")
        .WithBlazorClientApp(frontend);

    if (builder.ExecutionContext.IsRunMode)
    {
        gateway.WithEndpoint("http", endpoint => endpoint.Port = 5133);
    }

    cli.WithEnvironment("AIFACTORY_WEB_URL", ReferenceExpression.Create($"{gateway.GetEndpoint("http")}/frontend/"));
}

builder.Build().Run();
