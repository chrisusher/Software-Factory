using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;

namespace API.Functions.Agents;

public sealed partial class AgentRegistryFunctions
{
    [Function("ListAgents")]
    public async Task<HttpResponseData> List(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "agents")] HttpRequestData request,
        CancellationToken cancellationToken)
    {
        var agents = await registry.ListAsync(cancellationToken);

        return await HttpResponses.JsonAsync(request, HttpStatusCode.OK, agents, cancellationToken);
    }
}
