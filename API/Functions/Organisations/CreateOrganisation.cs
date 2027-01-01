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
            organisation = await JsonSerializer.DeserializeAsync<Organisation>(request.Body, HttpResponses.JsonOptions, cancellationToken);
        }
        catch (JsonException)
        {
            return await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest, new
            {
                error = "Invalid organisation JSON."
            }, cancellationToken);
        }

        if (organisation is null || string.IsNullOrWhiteSpace(organisation.AzureDevOpsOrganisationUrl))
        {
            return await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest, new
            {
                error = "Azure DevOps organisation URL is required."
            }, cancellationToken);
        }

        if (!await registry.TryCreateAsync(organisation, cancellationToken))
        {
            return await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest, new
            {
                error = "Azure DevOps organisation URL is invalid."
            }, cancellationToken);
        }

        return await HttpResponses.JsonAsync(request, HttpStatusCode.Created, organisation, cancellationToken);
    }
}
