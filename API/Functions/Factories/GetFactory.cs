using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Factories;

namespace API.Functions.Factories;

public sealed class GetFactory(FactoryRegistry registry)
{
    [Function("GetFactory")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "projects/{projectId}/factories/{organisationId}/{id}")] HttpRequestData request,
        string projectId,
        string organisationId,
        string id,
        CancellationToken cancellationToken)
    {
        var factory = await registry.FindAsync(organisationId, projectId, id, cancellationToken);

        return factory is null
            ? HttpResponses.Empty(request, HttpStatusCode.NotFound)
            : await HttpResponses.JsonAsync(request, HttpStatusCode.OK, factory, cancellationToken);
    }
}
