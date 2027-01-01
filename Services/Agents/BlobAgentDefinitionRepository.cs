using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Shared.Agents;
using Shared.Interfaces;

namespace Services.Agents;

public sealed class BlobAgentDefinitionRepository(BlobServiceClient client) : IAgentDefinitionRepository
{
    private const string ContainerName = "agent-definitions";
    private const string DefinitionFileName = "AGENT.md";

    public async Task<List<AgentDefinition>> ListAsync(CancellationToken cancellationToken)
    {
        var container = await GetContainerAsync(cancellationToken);
        var definitions = new List<AgentDefinition>();

        await foreach (var blob in container.GetBlobsAsync(cancellationToken: cancellationToken))
        {
            if (!IsDefinitionBlob(blob.Name))
            {
                continue;
            }

            var download = await container.GetBlobClient(blob.Name).DownloadContentAsync(cancellationToken);
            definitions.Add(AgentDefinitionMarkdown.Parse(download.Value.Content.ToString()));
        }

        return definitions;
    }

    public async Task<bool> ExistsAsync(string id, CancellationToken cancellationToken)
    {
        var container = await GetContainerAsync(cancellationToken);
        var result = await container.GetBlobClient(GetDefinitionBlobName(id)).ExistsAsync(cancellationToken);

        return result.Value;
    }

    public async Task<bool> TryCreateAsync(AgentDefinition definition, CancellationToken cancellationToken)
    {
        var container = await GetContainerAsync(cancellationToken);

        try
        {
            foreach (var resource in definition.Resources)
            {
                if (!IsValidResourcePath(resource.Path))
                {
                    throw new InvalidOperationException($"Agent resource path '{resource.Path}' is invalid.");
                }

                var content = Convert.FromBase64String(resource.ContentBase64);
                var resourceBlob = container.GetBlobClient($"{definition.Id}/{resource.Path}");
                await resourceBlob.UploadAsync(BinaryData.FromBytes(content), overwrite: true, cancellationToken);
            }

            var blob = container.GetBlobClient(GetDefinitionBlobName(definition.Id));
            await blob.UploadAsync(BinaryData.FromString(AgentDefinitionMarkdown.Format(definition)), overwrite: false, cancellationToken);

            return true;
        }
        catch (RequestFailedException exception) when (exception.Status is 409 or 412)
        {
            return false;
        }
    }

    public async Task UpsertAsync(AgentDefinition definition, CancellationToken cancellationToken)
    {
        var container = await GetContainerAsync(cancellationToken);
        var definitionBlobName = GetDefinitionBlobName(definition.Id);
        var expectedResourceBlobNames = new HashSet<string>(StringComparer.Ordinal);

        foreach (var resource in definition.Resources)
        {
            if (!IsValidResourcePath(resource.Path))
            {
                throw new InvalidOperationException($"Agent resource path '{resource.Path}' is invalid.");
            }

            var resourceBlobName = $"{definition.Id}/{resource.Path}";
            expectedResourceBlobNames.Add(resourceBlobName);
            await container.GetBlobClient(resourceBlobName)
                .UploadAsync(BinaryData.FromBytes(Convert.FromBase64String(resource.ContentBase64)), overwrite: true, cancellationToken);
        }

        await container.GetBlobClient(definitionBlobName)
            .UploadAsync(BinaryData.FromString(AgentDefinitionMarkdown.Format(definition)), overwrite: true, cancellationToken);

        await foreach (var blob in container.GetBlobsAsync(BlobTraits.None, BlobStates.None, $"{definition.Id}/", cancellationToken))
        {
            if (blob.Name != definitionBlobName && !expectedResourceBlobNames.Contains(blob.Name))
            {
                await container.DeleteBlobIfExistsAsync(blob.Name, cancellationToken: cancellationToken);
            }
        }
    }

    private async Task<BlobContainerClient> GetContainerAsync(CancellationToken cancellationToken)
    {
        var container = client.GetBlobContainerClient(ContainerName);
        await container.CreateIfNotExistsAsync(cancellationToken: cancellationToken);

        return container;
    }

    private static string GetDefinitionBlobName(string id) => $"{id}/{DefinitionFileName}";

    private static bool IsDefinitionBlob(string name) => name.EndsWith($"/{DefinitionFileName}", StringComparison.Ordinal) &&
        name.Count(character => character == '/') == 1;

    private static bool IsValidResourcePath(string path) => !string.IsNullOrWhiteSpace(path) &&
        !path.StartsWith("/", StringComparison.Ordinal) && !path.Contains('\\') &&
        path.Split('/').All(segment => segment.Length > 0 && segment is not ("." or "..")) &&
        !path.Equals(DefinitionFileName, StringComparison.OrdinalIgnoreCase);
}
