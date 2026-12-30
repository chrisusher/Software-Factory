using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Users;
using Shared.Enums;
using Shared.Users;

namespace API.Functions.Users;

public sealed class CreateUser(AccountUserRegistry registry)
{
    [Function("CreateUser")]
    public async Task<HttpResponseData> Run([HttpTrigger(AuthorizationLevel.Function, "post", Route = "users")] HttpRequestData request, CancellationToken token)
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
        var result = await registry.TryCreateAsync(user, token);

        return result switch
        {
            AccountUserWriteResult.Created => await HttpResponses.JsonAsync(request, HttpStatusCode.Created, user!, token),
            AccountUserWriteResult.Duplicate => await HttpResponses.JsonAsync(request, HttpStatusCode.Conflict, new
            {
                error = "User ID or email address already exists."
            }, token),
            AccountUserWriteResult.Invalid => await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest, new
            {
                error = "User details, a GitHub username, and an existing organisation are required."
            }, token),
            _ => throw new InvalidOperationException("Unexpected user creation result.")
        };
    }
}
