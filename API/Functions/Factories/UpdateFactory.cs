using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Factories;
using Shared.Factories;

namespace API.Functions.Factories;

public sealed class UpdateFactory(FactoryRegistry registry)
{
    [Function("UpdateFactory")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "put", Route = "projects/{projectId}/factories/{organisationId}/{id}")] HttpRequestData request,
        string projectId,
        string organisationId,
        string id,
        CancellationToken cancellationToken)
    {
        Factory? factory;

        try
        {
            factory = await JsonSerializer.DeserializeAsync<Factory>(request.Body, HttpResponses.JsonOptions, cancellationToken);
        }
        catch (JsonException)
        {
            return await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest, new
            {
                error = "Invalid factory JSON."
            }, cancellationToken);
        }

        var updated = await registry.TryUpdateAsync(organisationId, projectId, id, factory, cancellationToken);

        return updated switch
        {
            true => await HttpResponses.JsonAsync(request, HttpStatusCode.OK, factory!, cancellationToken),
            false => HttpResponses.Empty(request, HttpStatusCode.NotFound),
            null => await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest,
                new
                {
                    error = "Factory ID and project ownership must match the route and the name must be valid."
                }, cancellationToken)
        };
    }
}
