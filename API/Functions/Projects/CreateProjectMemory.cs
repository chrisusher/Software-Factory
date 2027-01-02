using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Projects;
using Shared.Enums;

namespace API.Functions.Projects;

public sealed class CreateProjectMemory(ProjectMemoryRegistry registry)
{
    [Function("CreateProjectMemory")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "projects/{projectId}/memories")] HttpRequestData request,
        string projectId,
        CancellationToken cancellationToken)
    {
        MemoryRequest? input;

        try
        {
            input = await JsonSerializer.DeserializeAsync<MemoryRequest>(request.Body, HttpResponses.JsonOptions, cancellationToken);
        }
        catch (JsonException)
        {
            input = null;
        }

        if (input is null)
        {
            return await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest, new
            {
                error = "Invalid memory JSON."
            }, cancellationToken);
        }

        var result = await registry.TryCreateAsync(projectId, input.Categories, input.Description, input.Markdown, cancellationToken);

        return result.Status switch
        {
            ProjectMemoryCreationStatus.Created => await HttpResponses.JsonAsync(request, HttpStatusCode.Created, result.Memory, cancellationToken),
            ProjectMemoryCreationStatus.ProjectMissing => HttpResponses.Empty(request, HttpStatusCode.NotFound),
            ProjectMemoryCreationStatus.Invalid => await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest,
                new
                {
                    error = "Categories, description, and Markdown are required; categories must be unique and non-empty."
                }, cancellationToken),
            _ => HttpResponses.Empty(request, HttpStatusCode.Conflict)
        };
    }

    private sealed record MemoryRequest(string[]? Categories, string? Description, string? Markdown);
}
