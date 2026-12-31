using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Projects;

namespace API.Functions.Projects;

public sealed class GetProject(ProjectRegistry registry)
{
    [Function("GetProject")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "projects/{projectId}")] HttpRequestData request,
        string projectId,
        CancellationToken cancellationToken)
    {
        var project = await registry.FindAsync(projectId, cancellationToken);

        return project is null
            ? HttpResponses.Empty(request, HttpStatusCode.NotFound)
            : await HttpResponses.JsonAsync(request, HttpStatusCode.OK, project, cancellationToken);
    }
}
