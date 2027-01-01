using Azure;
using Azure.Storage.Blobs;
using Shared.Agents;
using Shared.Interfaces;
using System.Text.Json;

namespace Services.Agents;

public sealed class BlobAgentDefinitionRepository(BlobServiceClient client) : IAgentDefinitionRepository
{
    private const string ContainerName = "agent-definitions";
    private const string DefinitionExtension = ".json";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<List<AgentDefinition>> ListAsync(CancellationToken cancellationToken)
    {
        var container = await GetContainerAsync(cancellationToken);
        var definitions = new List<AgentDefinition>();

        await foreach (var blob in container.GetBlobsAsync(cancellationToken: cancellationToken))
        {
            if (!blob.Name.EndsWith(DefinitionExtension, StringComparison.Ordinal))
            {
                continue;
            }

            var download = await container.GetBlobClient(blob.Name).DownloadContentAsync(cancellationToken);
            var definition = download.Value.Content.ToObjectFromJson<AgentDefinition>(JsonOptions)
                ?? throw new JsonException($"Agent definition blob '{blob.Name}' was empty.");
            definitions.Add(definition);
        }

        return definitions;
    }

    public async Task<bool> ExistsAsync(string id, CancellationToken cancellationToken)
    {
        var container = await GetContainerAsync(cancellationToken);
        var result = await container.GetBlobClient(GetBlobName(id)).ExistsAsync(cancellationToken);

        return result.Value;
    }

    public async Task<bool> TryCreateAsync(AgentDefinition definition, CancellationToken cancellationToken)
    {
        var container = await GetContainerAsync(cancellationToken);
        var blob = container.GetBlobClient(GetBlobName(definition.Id));

        try
        {
            await blob.UploadAsync(BinaryData.FromObjectAsJson(definition, JsonOptions), overwrite: false, cancellationToken);

            return true;
        }
        catch (RequestFailedException exception) when (exception.Status is 409 or 412)
        {
            return false;
        }
    }

    private async Task<BlobContainerClient> GetContainerAsync(CancellationToken cancellationToken)
    {
        var container = client.GetBlobContainerClient(ContainerName);
        await container.CreateIfNotExistsAsync(cancellationToken: cancellationToken);

        return container;
    }

    private static string GetBlobName(string id) => $"{id}{DefinitionExtension}";
}
