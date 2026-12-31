using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Projects;
using Shared.Projects;

namespace API.Functions.Projects;

public sealed class UpdateProject(ProjectRegistry registry)
{
    [Function("UpdateProject")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "put", Route = "organisations/{organisationId}/projects/{id}")] HttpRequestData request,
        string organisationId,
        string id,
        CancellationToken cancellationToken)
    {
        Project? project;

        try
        {
            project = await JsonSerializer.DeserializeAsync<Project>(request.Body, HttpResponses.JsonOptions, cancellationToken);
        }
        catch (JsonException)
        {
            return await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest, new
            {
                error = "Invalid project JSON."
            }, cancellationToken);
        }

        var updated = await registry.TryUpdateAsync(organisationId, id, project, cancellationToken);

        return updated switch
        {
            true => await HttpResponses.JsonAsync(request, HttpStatusCode.OK, project!, cancellationToken),
            false => HttpResponses.Empty(request, HttpStatusCode.NotFound),
            null => await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest,
                new
                {
                    error = "Project ID must match the route and the organisation and project name must be valid."
                }, cancellationToken)
        };
    }
}
