using AppHost;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using NUnit.Framework;

namespace Tests;

[TestFixture]
public sealed class CliTerminalResourceTests
{
    [Test]
    public void CliIsAnInteractiveDotnetProjectResource()
    {
        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions
        {
            Args = [],
            ProjectDirectory = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "../../../../AppHost"))
        });
        var api = builder.AddExecutable("api", "dotnet", ".").WithHttpEndpoint();
        var cli = CliTerminalResources.Add(builder, api.GetEndpoint("http"));

        Assert.Multiple(() =>
        {
            Assert.That(cli.Resource.Name, Is.EqualTo("cli"));
            Assert.That(cli.Resource.Annotations.Count(annotation => annotation.GetType().Name == "TerminalAnnotation"), Is.EqualTo(1));
        });
    }
}
