using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Agents;

namespace API.Functions.Agents;

public sealed class GetFactoryAgent(FactoryAgentRegistry registry)
{
    [Function("GetFactoryAgent")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "factories/{factoryId}/agents/{id}")] HttpRequestData request,
        string factoryId,
        string id,
        CancellationToken cancellationToken)
    {
        var agent = await registry.FindAsync(factoryId, id, cancellationToken);

        return agent is null
            ? HttpResponses.Empty(request, HttpStatusCode.NotFound)
            : await HttpResponses.JsonAsync(request, HttpStatusCode.OK, agent, cancellationToken);
    }
}
