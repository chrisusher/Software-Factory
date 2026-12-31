using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Factories;
using Shared.Factories;

namespace API.Functions.Factories;

public sealed class CreateFactory(FactoryRegistry registry)
{
    [Function("CreateFactory")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "factories")] HttpRequestData request,
        CancellationToken cancellationToken)
    {
        Factory? factory;

        try
        {
            factory = await JsonSerializer.DeserializeAsync<Factory>(request.Body, HttpResponses.JsonOptions, cancellationToken);
        }
        catch (JsonException)
        {
            return await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest, new
            {
                error = "Invalid factory JSON."
            }, cancellationToken);
        }

        if (factory is null || string.IsNullOrWhiteSpace(factory.Id) || string.IsNullOrWhiteSpace(factory.OrganisationId) ||
            string.IsNullOrWhiteSpace(factory.ProjectId) || string.IsNullOrWhiteSpace(factory.Name))
        {
            return await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest,
                new
                {
                    error = "Factory ID, organisation ID, project ID, and name are required."
                }, cancellationToken);
        }

        if (!await registry.TryCreateAsync(factory, cancellationToken))
        {
            var exists = await registry.FindAsync(factory.OrganisationId, factory.ProjectId, factory.Id, cancellationToken) is not null;

            return await HttpResponses.JsonAsync(request, exists ? HttpStatusCode.Conflict : HttpStatusCode.BadRequest,
                new
                {
                    error = exists ? "Factory already exists." : "Factory or project reference is invalid."
                }, cancellationToken);
        }

        return await HttpResponses.JsonAsync(request, HttpStatusCode.Created, factory, cancellationToken);
    }
}
