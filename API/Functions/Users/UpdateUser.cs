using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Users;
using Shared.Users;

namespace API.Functions.Users;

public sealed class UpdateUser(AccountUserRegistry registry)
{
    [Function("UpdateUser")]
    public async Task<HttpResponseData> Run([HttpTrigger(AuthorizationLevel.Function, "put", Route = "users/{id}")] HttpRequestData request, string id, CancellationToken token)
    {
        AccountUser? user;

        try
        {
            user = await JsonSerializer.DeserializeAsync<AccountUser>(request.Body, HttpResponses.JsonOptions, token);
        }
        catch (JsonException)
        {
            return await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest, new
            {
                error = "Invalid user JSON."
            }, token);
        }
        var result = await registry.TryUpdateAsync(id, user, token);

        return result switch
        {
            true => await HttpResponses.JsonAsync(request, HttpStatusCode.OK, user!, token),
            false => HttpResponses.Empty(request, HttpStatusCode.NotFound),
            null => await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest, new
            {
                error = "User ID must match the route and OrganisationId must reference an existing organisation."
            }, token)
        };
    }
}
