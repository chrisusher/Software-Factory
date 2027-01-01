using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Repos;
using Shared.Repos;

namespace API.Functions.Repos;

public sealed class CreateRepo(RepoRegistry registry)
{
    [Function("CreateRepo")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "projects/{projectId}/repos")] HttpRequestData request,
        string projectId,
        CancellationToken cancellationToken)
    {
        Repo? repo;

        try
        {
            repo = await JsonSerializer.DeserializeAsync<Repo>(request.Body, HttpResponses.JsonOptions, cancellationToken);
        }
        catch (JsonException)
        {
            return await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest, new
            {
                error = "Invalid repo JSON."
            }, cancellationToken);
        }

        if (repo is null || repo.ProjectId is null || repo.ProjectId != projectId)
        {
            return await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest,
                new
                {
                    error = "Repo project ID must match the route and provider must be ADO or GitHub."
                }, cancellationToken);
        }

        if (!await registry.TryCreateAsync(projectId, repo, cancellationToken))
        {
            return await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest,
                new
                {
                    error = "Repo or project reference is invalid."
                }, cancellationToken);
        }

        return await HttpResponses.JsonAsync(request, HttpStatusCode.Created, repo, cancellationToken);
    }
}
