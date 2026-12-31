using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Factories;

namespace API.Functions.Factories;

public sealed class DeleteFactory(FactoryRegistry registry)
{
    [Function("DeleteFactory")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "delete", Route = "projects/{projectId}/factories/{organisationId}/{id}")] HttpRequestData request,
        string projectId,
        string organisationId,
        string id,
        CancellationToken cancellationToken) =>
        await registry.TryDeleteAsync(organisationId, projectId, id, cancellationToken)
            ? HttpResponses.Empty(request, HttpStatusCode.NoContent)
            : HttpResponses.Empty(request, HttpStatusCode.NotFound);
}
