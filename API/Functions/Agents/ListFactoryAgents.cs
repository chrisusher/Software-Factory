using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Agents;

namespace API.Functions.Agents;

public sealed class ListFactoryAgents(FactoryAgentRegistry registry)
{
    [Function("ListFactoryAgents")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "factories/{factoryId}/agents")] HttpRequestData request,
        string factoryId,
        CancellationToken cancellationToken) =>
        await HttpResponses.JsonAsync(request, HttpStatusCode.OK, await registry.ListAsync(factoryId, cancellationToken), cancellationToken);
}
