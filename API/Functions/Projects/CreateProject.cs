using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Projects;
using Shared.Projects;

namespace API.Functions.Projects;

public sealed class CreateProject(ProjectRegistry registry)
{
    [Function("CreateProject")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "projects")] HttpRequestData request,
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

        if (project is null || string.IsNullOrWhiteSpace(project.Id) || string.IsNullOrWhiteSpace(project.OrganisationId) ||
            string.IsNullOrWhiteSpace(project.AzureDevOpsProjectName))
        {
            return await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest,
                new
                {
                    error = "Project ID, organisation ID, and Azure DevOps project name are required."
                }, cancellationToken);
        }

        if (!await registry.TryCreateAsync(project, cancellationToken))
        {
            var exists = await registry.FindAsync(project.OrganisationId, project.Id, cancellationToken) is not null;

            return await HttpResponses.JsonAsync(request, exists ? HttpStatusCode.Conflict : HttpStatusCode.BadRequest,
                new
                {
                    error = exists ? "Project already exists." : "Project or organisation reference is invalid."
                }, cancellationToken);
        }

        return await HttpResponses.JsonAsync(request, HttpStatusCode.Created, project, cancellationToken);
    }
}
