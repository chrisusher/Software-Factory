using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Authentication;
using Shared.Authentication;

namespace API.Functions;

public sealed partial class DeviceLogin
{
    [Function("ApproveDeviceLogin")]
    public async Task<HttpResponseData> Approve(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", "options", Route = "device-login/approve")] HttpRequestData request,
        CancellationToken cancellationToken)
    {
        if (request.Method.Equals("OPTIONS", StringComparison.OrdinalIgnoreCase))
        {
            return request.CreateResponse(HttpStatusCode.NoContent);
        }

        var address = request.FunctionContext.GetHttpContext()?.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        if (!AllowApprovalAttempt(address))
        {
            return await HttpResponses.JsonAsync(request, HttpStatusCode.TooManyRequests, new
            {
                error = "Too many attempts. Try again later."
            }, cancellationToken);
        }

        try
        {
            var body = await JsonSerializer.DeserializeAsync<ApproveDeviceLoginRequest>(request.Body, HttpResponses.JsonOptions, cancellationToken);
            var approved = await service.ApproveAsync(body?.UserCode ?? string.Empty, cancellationToken);

            return approved
                ? await HttpResponses.JsonAsync(request, HttpStatusCode.OK, new
                {
                    approved = true
                }, cancellationToken)
                : await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest, new
                {
                    error = "The code is invalid, expired, or already used."
                }, cancellationToken);
        }
        catch (JsonException)
        {
            return await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest, new
            {
                error = "Enter an eight-digit code."
            }, cancellationToken);
        }
    }

}
