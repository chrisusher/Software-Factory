using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Organisations;

namespace API.Functions.Organisations;

public sealed class DeleteOrganisation(OrganisationRegistry registry)
{
    [Function("DeleteOrganisation")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "delete", Route = "organisations/{id}")] HttpRequestData request,
        string id,
        CancellationToken cancellationToken) =>
        await registry.TryDeleteAsync(id, cancellationToken)
            ? HttpResponses.Empty(request, HttpStatusCode.NoContent)
            : HttpResponses.Empty(request, HttpStatusCode.NotFound);
}
