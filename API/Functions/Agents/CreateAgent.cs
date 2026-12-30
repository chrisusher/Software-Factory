using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Agents;
using Shared.Agents;
using Shared.Enums;

namespace API.Functions.Agents;

public sealed partial class AgentRegistryFunctions
{
    [Function("CreateAgent")]
    public async Task<HttpResponseData> Create(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "agents")] HttpRequestData request,
        CancellationToken cancellationToken)
    {
        AgentDefinition? definition;

        try
        {
            definition = await JsonSerializer.DeserializeAsync<AgentDefinition>(request.Body, HttpResponses.JsonOptions, cancellationToken);
        }
        catch (JsonException)
        {
            return await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest, new
            {
                error = "Invalid agent definition JSON."
            }, cancellationToken);
        }

        var result = await registry.CreateAsync(definition, cancellationToken);

        return result.Status switch
        {
            AgentCreationStatus.Created => await HttpResponses.JsonAsync(request, HttpStatusCode.Created, definition, cancellationToken),
            AgentCreationStatus.Invalid => await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest, new
            {
                error = result.Error
            }, cancellationToken),
            AgentCreationStatus.Duplicate => await HttpResponses.JsonAsync(request, HttpStatusCode.Conflict, new
            {
                error = result.Error
            }, cancellationToken),
            _ => throw new InvalidOperationException($"Unexpected agent creation status '{result.Status}'.")
        };
    }
}
