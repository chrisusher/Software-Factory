using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Organisations;

namespace API.Functions.Organisations;

public sealed class GetOrganisation(OrganisationRegistry registry)
{
    [Function("GetOrganisation")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "organisations/{id}")] HttpRequestData request,
        string id,
        CancellationToken cancellationToken)
    {
        var organisation = await registry.FindAsync(id, cancellationToken);

        return organisation is null
            ? OrganisationResponses.Empty(request, HttpStatusCode.NotFound)
            : await OrganisationResponses.JsonAsync(request, HttpStatusCode.OK, organisation, cancellationToken);
    }
}
