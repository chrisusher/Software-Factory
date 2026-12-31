using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Projects;

namespace API.Functions.Projects;

public sealed class GetProject(ProjectRegistry registry)
{
    [Function("GetProject")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "organisations/{organisationId}/projects/{id}")] HttpRequestData request,
        string organisationId,
        string id,
        CancellationToken cancellationToken)
    {
        var project = await registry.FindAsync(organisationId, id, cancellationToken);

        return project is null
            ? HttpResponses.Empty(request, HttpStatusCode.NotFound)
            : await HttpResponses.JsonAsync(request, HttpStatusCode.OK, project, cancellationToken);
    }
}
