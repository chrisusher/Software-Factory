using System.Net;
using System.Text;
using CLI;
using NUnit.Framework;

namespace Tests;

[TestFixture]
public sealed class UsersCommandTests
{
    [TestCase("users create member --email member@example.com --organisation-id team", "AIFACTORY_CREATE_USER_KEY", "POST", "/api/users", true)]
    [TestCase("users create member --email member@example.com --organisation-id team --github-username octocat", "AIFACTORY_CREATE_USER_KEY", "POST", "/api/users", true)]
    [TestCase("users get member", "AIFACTORY_READ_USER_KEY", "GET", "/api/users/member", false)]
    [TestCase("users update member --email updated@example.com --organisation-id team", "AIFACTORY_UPDATE_USER_KEY", "PUT", "/api/users/member", true)]
    [TestCase("users update member --email updated@example.com --organisation-id team --github-username octo-user", "AIFACTORY_UPDATE_USER_KEY", "PUT", "/api/users/member", true)]
    [TestCase("users delete member", "AIFACTORY_DELETE_USER_KEY", "DELETE", "/api/users/member", false)]
    [TestCase("users list", "AIFACTORY_LIST_USER_KEY", "GET", "/api/users", false)]
    public async Task Invoke_Command_SendsExpectedFunctionRequest(string command, string keyName, string method, string path, bool hasBody)
    {
        var previous = Environment.GetEnvironmentVariable(keyName);
        Environment.SetEnvironmentVariable(keyName, "function-key");

        try
        {
            var handler = new UserHandler();
            var exitCode = await LoginCommand.InvokeLineAsync(command, handler);

            Assert.That(exitCode, Is.Zero);
            Assert.Multiple(() =>
            {
                Assert.That(handler.Method, Is.EqualTo(new HttpMethod(method)));
                Assert.That(handler.Path, Is.EqualTo(path));
                Assert.That(handler.Key, Is.EqualTo("function-key"));
                Assert.That(handler.Body is not null, Is.EqualTo(hasBody));

                if (hasBody)
                {
                    Assert.That(handler.Body, Does.Contain("\"organisationId\":\"team\""));
                    Assert.That(handler.Body, Does.Contain("\"gitHubUsername\":"));
                }
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable(keyName, previous);
        }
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
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(token);

            if (request.Method == HttpMethod.Delete)
            {
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            var response = request.Method == HttpMethod.Post ? HttpStatusCode.Created : HttpStatusCode.OK;
            var content = request.Method == HttpMethod.Get && request.RequestUri!.AbsolutePath.EndsWith("/member", StringComparison.Ordinal)
                ? "{\"id\":\"member\",\"email\":\"member@example.com\",\"organisationId\":\"team\",\"gitHubUsername\":\"octocat\"}"
                : request.Method == HttpMethod.Get ? "[]" : "{}";

            return new HttpResponseMessage(response)
            {
                Content = new StringContent(content, Encoding.UTF8, "application/json")
            };
        }
    }
}
