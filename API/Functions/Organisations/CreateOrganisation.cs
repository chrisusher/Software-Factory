using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Organisations;
using Shared.Organisations;

namespace API.Functions.Organisations;

public sealed class CreateOrganisation(OrganisationRegistry registry)
{
    [Function("CreateOrganisation")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "organisations")] HttpRequestData request,
        CancellationToken cancellationToken)
    {
        Organisation? organisation;

        try
        {
            organisation = await JsonSerializer.DeserializeAsync<Organisation>(request.Body, new JsonSerializerOptions(JsonSerializerDefaults.Web), cancellationToken);
        }
        catch (JsonException)
        {
            return await OrganisationResponses.JsonAsync(request, HttpStatusCode.BadRequest, new
            {
                error = "Invalid organisation JSON."
            }, cancellationToken);
        }

        if (organisation is null || string.IsNullOrWhiteSpace(organisation.Id) || string.IsNullOrWhiteSpace(organisation.AzureDevOpsOrganisationUrl))
        {
            return await OrganisationResponses.JsonAsync(request, HttpStatusCode.BadRequest, new
            {
                error = "Organisation ID and Azure DevOps organisation URL are required."
            }, cancellationToken);
        }

        if (!await registry.TryCreateAsync(organisation, cancellationToken))
        {
            var exists = await registry.FindAsync(organisation.Id, cancellationToken) is not null;
            var status = exists ? HttpStatusCode.Conflict : HttpStatusCode.BadRequest;

            return await OrganisationResponses.JsonAsync(request, status, new
            {
                error = exists ? "Organisation already exists." : "Organisation ID or Azure DevOps organisation URL is invalid."
            }, cancellationToken);
        }

        return await OrganisationResponses.JsonAsync(request, HttpStatusCode.Created, organisation, cancellationToken);
    }
}
