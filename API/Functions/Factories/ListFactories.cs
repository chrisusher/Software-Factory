using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Factories;

namespace API.Functions.Factories;

public sealed class ListFactories(FactoryRegistry registry)
{
    [Function("ListFactories")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "projects/{projectId}/factories")] HttpRequestData request,
        string projectId,
        CancellationToken cancellationToken) =>
        await HttpResponses.JsonAsync(request, HttpStatusCode.OK, await registry.ListAsync(projectId, cancellationToken), cancellationToken);
}
