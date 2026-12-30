using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Organisations;
using Shared.Organisations;

namespace API.Functions.Organisations;

public sealed class UpdateOrganisation(OrganisationRegistry registry)
{
    [Function("UpdateOrganisation")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "put", Route = "organisations/{id}")] HttpRequestData request,
        string id,
        CancellationToken cancellationToken)
    {
        Organisation? organisation;

        try
        {
            organisation = await JsonSerializer.DeserializeAsync<Organisation>(request.Body, HttpResponses.JsonOptions, cancellationToken);
        }
        catch (JsonException)
        {
            return await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest, new
            {
                error = "Invalid organisation JSON."
            }, cancellationToken);
        }

        var updated = await registry.TryUpdateAsync(id, organisation, cancellationToken);

        return updated switch
        {
            true => await HttpResponses.JsonAsync(request, HttpStatusCode.OK, organisation!, cancellationToken),
            false => HttpResponses.Empty(request, HttpStatusCode.NotFound),
            null => await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest, new
            {
                error = "Organisation ID must match the route and its URL must be a valid Azure DevOps organisation URL."
            }, cancellationToken)
        };
    }
}
