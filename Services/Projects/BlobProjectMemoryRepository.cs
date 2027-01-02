using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Shared.Interfaces;
using Shared.Projects;

namespace Services.Projects;

public sealed class BlobProjectMemoryRepository(BlobServiceClient client) : IProjectMemoryRepository
{
    private const string ContainerName = "memories";

    public async Task<List<ProjectMemory>> ListAsync(string projectId, CancellationToken cancellationToken)
    {
        var container = client.GetBlobContainerClient(ContainerName);
        var memories = new List<ProjectMemory>();

        await foreach (var blob in container.GetBlobsAsync(
            BlobTraits.None,
            BlobStates.None,
            $"{projectId}/",
            cancellationToken))
        {
            var id = Path.GetFileNameWithoutExtension(blob.Name);

            if (blob.Name != GetBlobName(projectId, id) || !Shared.Identifiers.EntityIds.IsValid(id))
            {
                continue;
            }

            var content = await container.GetBlobClient(blob.Name).DownloadContentAsync(cancellationToken);
            memories.Add(ProjectMemoryMarkdown.Parse(content.Value.Content.ToString(), projectId, id));
        }

        return memories;
    }

    public async Task<ProjectMemory?> FindAsync(string projectId, string memoryId, CancellationToken cancellationToken)
    {
        var blob = client.GetBlobContainerClient(ContainerName).GetBlobClient(GetBlobName(projectId, memoryId));
        var exists = await blob.ExistsAsync(cancellationToken);

        if (!exists.Value)
        {
            return null;
        }

        var content = await blob.DownloadContentAsync(cancellationToken);

        return ProjectMemoryMarkdown.Parse(content.Value.Content.ToString(), projectId, memoryId);
    }

    public async Task<bool> TryCreateAsync(ProjectMemory memory, CancellationToken cancellationToken)
    {
        var blob = client.GetBlobContainerClient(ContainerName).GetBlobClient(GetBlobName(memory.ProjectId, memory.Id));

        try
        {
            await blob.UploadAsync(BinaryData.FromString(ProjectMemoryMarkdown.Format(memory)), overwrite: false, cancellationToken);

            return true;
        }
        catch (RequestFailedException exception) when (exception.Status is 409 or 412)
        {
            return false;
        }
    }

    private static string GetBlobName(string projectId, string memoryId) => $"{projectId}/{memoryId}.md";
}
