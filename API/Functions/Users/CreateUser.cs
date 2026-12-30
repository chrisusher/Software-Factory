using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Users;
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
            true => await HttpResponses.JsonAsync(request, HttpStatusCode.Created, user!, token),
            false => await HttpResponses.JsonAsync(request, HttpStatusCode.Conflict, new
            {
                error = "User already exists."
            }, token),
            null => await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest, new
            {
                error = "User details and an existing organisation are required."
            }, token)
        };
    }
}
