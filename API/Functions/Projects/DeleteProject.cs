using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Projects;

namespace API.Functions.Projects;

public sealed class DeleteProject(ProjectRegistry registry)
{
    [Function("DeleteProject")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "delete", Route = "organisations/{organisationId}/projects/{id}")] HttpRequestData request,
        string organisationId,
        string id,
        CancellationToken cancellationToken) =>
        await registry.TryDeleteAsync(organisationId, id, cancellationToken)
            ? HttpResponses.Empty(request, HttpStatusCode.NoContent)
            : HttpResponses.Empty(request, HttpStatusCode.NotFound);
}
