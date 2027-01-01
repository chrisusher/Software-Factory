using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Agents;

namespace API.Functions.Agents;

public sealed class DeleteFactoryAgent(FactoryAgentRegistry registry)
{
    [Function("DeleteFactoryAgent")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "delete", Route = "factories/{factoryId}/agents/{id}")] HttpRequestData request,
        string factoryId,
        string id,
        CancellationToken cancellationToken) =>
        await registry.TryDeleteAsync(factoryId, id, cancellationToken)
            ? HttpResponses.Empty(request, HttpStatusCode.NoContent)
            : HttpResponses.Empty(request, HttpStatusCode.NotFound);
}
