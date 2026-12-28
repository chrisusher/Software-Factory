using Azure.Storage.Blobs;
using Shared.Interfaces;

namespace Services.Agents;

public sealed class BlobAgentInstructionsStore(BlobServiceClient client) : IAgentInstructionsStore
{
    private const string ContainerName = "agent-instructions";

    public async Task WriteAsync(string path, string instructions, CancellationToken cancellationToken)
    {
        var container = client.GetBlobContainerClient(ContainerName);
        await container.CreateIfNotExistsAsync(cancellationToken: cancellationToken);
        await container.GetBlobClient(path).UploadAsync(BinaryData.FromString(instructions), cancellationToken);
    }

    public async Task<string> ReadAsync(string path, CancellationToken cancellationToken)
    {
        var content = await client.GetBlobContainerClient(ContainerName).GetBlobClient(path).DownloadContentAsync(cancellationToken);

        return content.Value.Content.ToString();
    }

    public async Task DeleteAsync(string path, CancellationToken cancellationToken)
    {
        await client.GetBlobContainerClient(ContainerName).GetBlobClient(path).DeleteIfExistsAsync(cancellationToken: cancellationToken);
    }
}
