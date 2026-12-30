using System.Text;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Moq;

namespace Tests;

internal static class FunctionTestResponses
{
    public static HttpRequestData Request(string body = "")
    {
        var context = Mock.Of<FunctionContext>();
        var response = new Mock<HttpResponseData>(context);
        response.SetupAllProperties();
        response.Object.Body = new MemoryStream();
        response.Object.Headers = new HttpHeadersCollection();
        var request = new Mock<HttpRequestData>(context);
        request.SetupGet(item => item.Body).Returns(new MemoryStream(Encoding.UTF8.GetBytes(body)));
        request.Setup(item => item.CreateResponse()).Returns(response.Object);

        return request.Object;
    }

    public static JsonDocument ReadJson(HttpResponseData response)
    {
        response.Body.Position = 0;

        return JsonDocument.Parse(response.Body);
    }
}
