using System.Net;
using System.Text;
using CLI;
using NUnit.Framework;

namespace Tests;

[TestFixture]
public sealed class UsersCommandTests
{
    [Test]
    public async Task Invoke_CreateUser_SendsFunctionRequest()
    {
        const string keyName = "AIFACTORY_CREATE_USER_KEY";
        var previous = Environment.GetEnvironmentVariable(keyName);
        Environment.SetEnvironmentVariable(keyName, "function-key");

        try
        {
            var handler = new UserHandler();
            var exitCode = await LoginCommand.InvokeLineAsync("users create member --email member@example.com --organisation-id team", handler);
            Assert.That(exitCode, Is.Zero);
            Assert.Multiple(() =>
            {
                Assert.That(handler.Method, Is.EqualTo(HttpMethod.Post));
                Assert.That(handler.Path, Is.EqualTo("/api/users"));
                Assert.That(handler.Key, Is.EqualTo("function-key"));
                Assert.That(handler.Body, Does.Contain("\"organisationId\":\"team\""));
            });
        }
        finally { Environment.SetEnvironmentVariable(keyName, previous); }
    }

    private sealed class UserHandler : HttpMessageHandler
    {
        public HttpMethod? Method
        {
            get; private set;
        }
        public string? Path
        {
            get; private set;
        }
        public string? Key
        {
            get; private set;
        }
        public string? Body
        {
            get; private set;
        }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Method = request.Method;
            Path = request.RequestUri!.PathAndQuery;
            Key = request.Headers.GetValues("x-functions-key").Single();
            Body = await request.Content!.ReadAsStringAsync(token);

            return new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json")
            };
        }
    }
}
