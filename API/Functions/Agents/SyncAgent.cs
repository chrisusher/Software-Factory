using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Shared.Agents;

namespace API.Functions.Agents;

public sealed partial class AgentRegistryFunctions
{
    [Function("SyncAgent")]
    public async Task<HttpResponseData> Sync(
        [HttpTrigger(AuthorizationLevel.Function, "put", Route = "agents/{id}")] HttpRequestData request,
        string id,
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

        var error = await registry.SyncAsync(id, definition, cancellationToken);

        return error is null
            ? await HttpResponses.JsonAsync(request, HttpStatusCode.OK, definition, cancellationToken)
            : await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest, new
            {
                error
            }, cancellationToken);
    }
}
