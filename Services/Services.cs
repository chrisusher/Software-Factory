using Azure.Storage.Blobs;
using ChrisUsher.Core.Services.Interfaces;
using ChrisUsher.Core.Services.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Azure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Services.Agents;
using Services.Authentication;
using Services.Database;
using Services.Factories;
using Services.WorkItems;
using Services.Organisations;
using Services.Projects;
using Services.Repos;
using Services.Users;
using Shared.Config;
using Shared.Interfaces;

namespace Services;

public static class Services
{
    public static IServiceCollection AddServices(
        this IServiceCollection services,
        IConfiguration configuration,
        bool includeCloudIntegrations
    )
    {
        services.AddLogging(logging =>
        {
            // Prevent Azure Storage logs from spamming unless there are errors
            logging.AddFilter("Azure.Storage.Blobs", LogLevel.Error);
            logging.AddFilter("Azure.Storage.Queues", LogLevel.Error);
            logging.AddFilter("Azure.Storage.Common", LogLevel.Error);
            logging.AddFilter("Azure.Storage", LogLevel.Error);
            logging.AddFilter("Azure.Core", LogLevel.Error);
            logging.AddFilter("Azure", LogLevel.Error);
            logging.AddFilter("Microsoft.Azure.Storage", LogLevel.Error);
            logging.AddFilter("Microsoft.Azure.WebJobs.Host.Blobs", LogLevel.Error);
            logging.AddFilter("Microsoft.Azure.WebJobs.Extensions.Storage", LogLevel.Error);

            // Suppress Azure Functions host internal storage operations
            logging.AddFilter((category, level) =>
            {
                // Filter out Azure Storage request/response logs that are Information level or lower
                if (category?.StartsWith("Azure.") == true && level <= LogLevel.Information)
                {
                    return false;
                }

                return true;
            });
        });

        var functionsConfig = configuration
            .GetSection("Functions")
            .Get<FunctionsConfig>() ?? new FunctionsConfig();

        var globalConfig = configuration
            .GetSection("Global")
            .Get<GlobalConfig>() ?? new GlobalConfig();

        if (includeCloudIntegrations)
        {
            #region Azure Services

            services.AddAzureClients(config =>
            {
                var storageConnectionString = configuration.GetConnectionString("Storage")
                    ?? throw new InvalidOperationException("ConnectionStrings:Storage is not set in configuration");

                config.AddBlobServiceClient(storageConnectionString)
                    .WithName("AI-Factory");

                var keyVaultUri = configuration["AI_FACTORY_SECRETS_URI"]
                    ?? throw new InvalidOperationException("AI_FACTORY_SECRETS_URI is not set in configuration");

                config.AddSecretClient(new Uri(keyVaultUri));
            });

            #endregion

            services.AddTransient<IStorageService>(serviceProvider =>
            {
                var blobServiceClient = serviceProvider.GetRequiredService<BlobServiceClient>();

                return new BlobStorageService(blobServiceClient);
            });
        }

        services.AddDbContext<DatabaseContext>(options =>
        {
            var accountEndpoint = NormaliseCosmosAccountEndpoint(configuration["database:accountEndpoint"] ?? configuration["database__accountEndpoint"] ?? string.Empty);
            var accountKey = configuration["Database:Key"] ?? configuration["Database__Key"] ?? string.Empty;

            var databaseName = ResolveCosmosDatabaseName(configuration, globalConfig.Environment);

            Console.WriteLine($"[AI-Factory] Using Cosmos endpoint '{accountEndpoint}' and database '{databaseName}'.");

            options.UseCosmos(
                accountEndpoint,
                accountKey,
                databaseName
            );


#if DEBUG
            options.EnableDetailedErrors();
            options.LogTo(Console.WriteLine, LogLevel.Information);
#endif
        });


        #region Config
        services.AddSingleton<TimeProvider>(TimeProvider.System);
        services.AddScoped<IDeviceLoginRepository, EfDeviceLoginRepository>();
        services.AddScoped<DeviceLoginService>();
        services.AddScoped<IWorkItemClaimRepository, EfWorkItemClaimRepository>();
        services.AddScoped<WorkItemTriggerService>();
        services.AddScoped<AzureDevOpsWorkItemProvider>();
        services.AddScoped<IAgentRepository, EfAgentRepository>();
        services.AddScoped<IFactoryRepository, EfFactoryRepository>();
        services.AddScoped<IOrganisationRepository, EfOrganisationRepository>();
        services.AddScoped<IProjectRepository, EfProjectRepository>();
        services.AddScoped<IProjectMemoryRepository>(serviceProvider =>
        {
            var config = serviceProvider.GetRequiredService<IConfiguration>();
            var connectionString = config.GetConnectionString("Storage") ?? config["AzureWebJobsStorage"]
                ?? throw new InvalidOperationException("ConnectionStrings:Storage or AzureWebJobsStorage must be configured for project memories.");

            return new BlobProjectMemoryRepository(new BlobServiceClient(connectionString));
        });
        services.AddScoped<IRepoRepository, EfRepoRepository>();
        services.AddScoped<IAccountUserRepository, EfAccountUserRepository>();
        services.AddScoped<AccountUserRegistry>();
        services.AddScoped<FactoryRegistry>();
        services.AddScoped<FactoryAgentRegistry>();
        services.AddScoped<OrganisationRegistry>();
        services.AddScoped<ProjectRegistry>();
        services.AddScoped<ProjectMemoryRegistry>();
        services.AddScoped<RepoRegistry>();
        services.AddScoped<IAgentDefinitionRepository>(serviceProvider =>
        {
            var config = serviceProvider.GetRequiredService<IConfiguration>();
            var connectionString = config.GetConnectionString("Storage") ?? config["AzureWebJobsStorage"]
                ?? throw new InvalidOperationException("ConnectionStrings:Storage or AzureWebJobsStorage must be configured for agent definitions.");

            return new BlobAgentDefinitionRepository(new BlobServiceClient(connectionString));
        });
        services.AddScoped<AgentRegistry>();
        services.AddSingleton(functionsConfig);
        services.AddSingleton(globalConfig);
        #endregion

        #region Repositories

        #endregion

        #region Services

        #region EF Core Services

        #endregion

        #endregion

        #region Clients

        #endregion

        services.AddSingleton(s => services.BuildServiceProvider());

        return services;
    }

    internal static string ResolveCosmosDatabaseName(IConfiguration configuration, string environment)
    {
        var configuredDatabaseName = configuration["Database:DatabaseName"] ?? configuration["Database__DatabaseName"];

        if (!string.IsNullOrWhiteSpace(configuredDatabaseName))
        {
            return configuredDatabaseName;
        }

        return $"StockTraderAgent-{environment ?? "Development"}";
    }

    internal static string NormaliseCosmosAccountEndpoint(string? accountEndpoint)
    {
        if (string.IsNullOrWhiteSpace(accountEndpoint))
        {
            return string.Empty;
        }

        var trimmed = accountEndpoint.Trim();

        if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed.TrimEnd('/') + "/";
        }

        if (trimmed.Contains("documents.azure.com", StringComparison.OrdinalIgnoreCase))
        {
            return $"https://{trimmed.Trim('/')}";
        }

        return $"https://{trimmed.Trim('/')}.documents.azure.com:443/";
    }
}
