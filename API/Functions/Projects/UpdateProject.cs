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
        [HttpTrigger(AuthorizationLevel.Function, "put", Route = "projects/{projectId}")] HttpRequestData request,
        string projectId,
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

        var updated = await registry.TryUpdateAsync(projectId, project, cancellationToken);

        return updated switch
        {
            true => await HttpResponses.JsonAsync(request, HttpStatusCode.OK, project!, cancellationToken),
            false => HttpResponses.Empty(request, HttpStatusCode.NotFound),
            null => await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest,
                new
                {
                    error = "Project ID and organisation must match the stored project, and the project name must be valid."
                }, cancellationToken)
        };
    }
}
