using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using NUnit.Framework;
using Services.Database;
using Shared.Repos;

namespace Tests;

[TestFixture]
public sealed class RepoModelTests
{
    [Test]
    public void CosmosModel_Repo_UsesProjectPartitionKeyAndCompositeIdentity()
    {
        using var context = new DatabaseContext(new DbContextOptionsBuilder<DatabaseContext>()
            .UseCosmos("https://localhost:8081", Convert.ToBase64String(new byte[64]), "test").Options);
        var entity = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Repo))!;

        Assert.Multiple(() =>
        {
            Assert.That(entity.GetContainer(), Is.EqualTo("Repos"));
            Assert.That(entity.GetPartitionKeyPropertyNames(), Is.EqualTo(new[] { nameof(Repo.ProjectId) }));
            Assert.That(entity.FindPrimaryKey()!.Properties.Select(property => property.Name),
                Is.EqualTo(new[] { nameof(Repo.ProjectId), nameof(Repo.Id) }));
            Assert.That(entity.FindProperty(nameof(Repo.Id))!.GetJsonPropertyName(), Is.EqualTo("id"));
            Assert.That(entity.FindProperty(nameof(Repo.ProjectId))!.GetJsonPropertyName(), Is.EqualTo(nameof(Repo.ProjectId)));
        });
    }
}
