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
        CancellationToken cancellationToken)
    {
        var agents = await registry.ListAsync(factoryId, cancellationToken);

        return agents is null
            ? HttpResponses.Empty(request, HttpStatusCode.NotFound)
            : await HttpResponses.JsonAsync(request, HttpStatusCode.OK, agents, cancellationToken);
    }
}
