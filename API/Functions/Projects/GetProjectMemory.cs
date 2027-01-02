using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Projects;

namespace API.Functions.Projects;

public sealed class GetProjectMemory(ProjectMemoryRegistry registry)
{
    [Function("GetProjectMemory")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "projects/{projectId}/memories/{memoryId}")] HttpRequestData request,
        string projectId,
        string memoryId,
        CancellationToken cancellationToken)
    {
        var memory = await registry.FindAsync(projectId, memoryId, cancellationToken);

        return memory is null
            ? HttpResponses.Empty(request, HttpStatusCode.NotFound)
            : await HttpResponses.JsonAsync(request, HttpStatusCode.OK, memory, cancellationToken);
    }
}
