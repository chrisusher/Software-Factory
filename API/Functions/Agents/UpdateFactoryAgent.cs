using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Agents;
using Shared.Agents;

namespace API.Functions.Agents;

public sealed class UpdateFactoryAgent(FactoryAgentRegistry registry)
{
    [Function("UpdateFactoryAgent")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "put", Route = "factories/{factoryId}/agents/{id}")] HttpRequestData request,
        string factoryId,
        string id,
        CancellationToken cancellationToken)
    {
        Agent? agent;

        try
        {
            agent = await JsonSerializer.DeserializeAsync<Agent>(request.Body, HttpResponses.JsonOptions, cancellationToken);
        }
        catch (JsonException)
        {
            return await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest, new
            {
                error = "Invalid agent JSON."
            }, cancellationToken);
        }

        var updated = await registry.TryUpdateAsync(factoryId, id, agent, cancellationToken);

        return updated switch
        {
            true => await HttpResponses.JsonAsync(request, HttpStatusCode.OK, agent!, cancellationToken),
            false => HttpResponses.Empty(request, HttpStatusCode.NotFound),
            null => await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest,
                new
                {
                    error = "Agent ID and factory ownership must match the route, and the name must be valid."
                }, cancellationToken)
        };
    }
}
