using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Organisations;

namespace API.Functions.Organisations;

public sealed class ListOrganisations(OrganisationRegistry registry)
{
    [Function("ListOrganisations")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "organisations")] HttpRequestData request,
        CancellationToken cancellationToken) =>
        await HttpResponses.JsonAsync(request, HttpStatusCode.OK, await registry.ListAsync(cancellationToken), cancellationToken);
}
