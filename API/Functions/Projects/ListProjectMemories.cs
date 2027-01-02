using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Projects;

namespace API.Functions.Projects;

public sealed class ListProjectMemories(ProjectMemoryRegistry registry)
{
    [Function("ListProjectMemories")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "projects/{projectId}/memories")] HttpRequestData request,
        string projectId,
        CancellationToken cancellationToken)
    {
        var memories = await registry.ListAsync(projectId, cancellationToken);

        return memories is null
            ? HttpResponses.Empty(request, HttpStatusCode.NotFound)
            : await HttpResponses.JsonAsync(request, HttpStatusCode.OK, memories, cancellationToken);
    }
}
