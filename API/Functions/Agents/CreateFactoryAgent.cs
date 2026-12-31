using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Agents;
using Shared.Agents;

namespace API.Functions.Agents;

public sealed class CreateFactoryAgent(FactoryAgentRegistry registry)
{
    [Function("CreateFactoryAgent")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "factories/{factoryId}/agents")] HttpRequestData request,
        string factoryId,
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

        if (agent is null || agent.FactoryId != factoryId || string.IsNullOrWhiteSpace(agent.Name))
        {
            return await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest,
                new
                {
                    error = "Factory ID and agent name are required, and factory ID must match the route."
                }, cancellationToken);
        }

        if (!await registry.TryCreateAsync(factoryId, agent, cancellationToken))
        {
            return await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest,
                new
                {
                    error = "Agent or factory reference is invalid."
                }, cancellationToken);
        }

        return await HttpResponses.JsonAsync(request, HttpStatusCode.Created, agent, cancellationToken);
    }
}
