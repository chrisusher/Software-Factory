using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Agents;

namespace API.Functions.Agents;

public sealed partial class AgentRegistryFunctions(AgentRegistry registry)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static async Task<HttpResponseData> RespondAsync<T>(
        HttpRequestData request, HttpStatusCode status, T value, CancellationToken cancellationToken)
    {
        var response = request.CreateResponse(status);
        response.Headers.Add("Content-Type", "application/json; charset=utf-8");
        response.Headers.Add("Cache-Control", "no-store");
        await JsonSerializer.SerializeAsync(response.Body, value, JsonOptions, cancellationToken);

        return response;
    }
}
