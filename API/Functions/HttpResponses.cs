using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker.Http;

namespace API.Functions;

internal static class HttpResponses
{
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task<HttpResponseData> JsonAsync<T>(
        HttpRequestData request,
        HttpStatusCode status,
        T value,
        CancellationToken cancellationToken)
    {
        var response = request.CreateResponse(status);
        response.Headers.Add("Content-Type", "application/json; charset=utf-8");
        response.Headers.Add("Cache-Control", "no-store");
        await JsonSerializer.SerializeAsync(response.Body, value, JsonOptions, cancellationToken);

        return response;
    }

    public static HttpResponseData Empty(HttpRequestData request, HttpStatusCode status) => request.CreateResponse(status);
}
