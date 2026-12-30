using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Users;
using Shared.Enums;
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
            AccountUserWriteResult.Updated => await HttpResponses.JsonAsync(request, HttpStatusCode.OK, user!, token),
            AccountUserWriteResult.NotFound => HttpResponses.Empty(request, HttpStatusCode.NotFound),
            AccountUserWriteResult.Duplicate => await HttpResponses.JsonAsync(request, HttpStatusCode.Conflict, new
            {
                error = "Email address already belongs to another user."
            }, token),
            AccountUserWriteResult.Invalid => await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest, new
            {
                error = "User ID must match the route, GitHub username must be provided, and OrganisationId must reference an existing organisation."
            }, token),
            _ => throw new InvalidOperationException("Unexpected user update result.")
        };
    }
}
