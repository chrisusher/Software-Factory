using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using NUnit.Framework;
using Services.Database;
using Shared.Factories;
using Shared.Agents;

namespace Tests;

[TestFixture]
public sealed class FactoryModelTests
{
    [Test]
    public void CosmosModel_Agent_UsesFactoryPartitionKeyAndCompositeIdentity()
    {
        using var context = new DatabaseContext(new DbContextOptionsBuilder<DatabaseContext>()
            .UseCosmos("https://localhost:8081", Convert.ToBase64String(new byte[64]), "test").Options);
        var entity = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Agent))!;

        Assert.Multiple(() =>
        {
            Assert.That(entity.GetContainer(), Is.EqualTo("Agents"));
            Assert.That(entity.GetPartitionKeyPropertyNames(), Is.EqualTo(new[] { nameof(Agent.FactoryId) }));
            Assert.That(entity.FindPrimaryKey()!.Properties.Select(property => property.Name),
                Is.EqualTo(new[] { nameof(Agent.FactoryId), nameof(Agent.Id) }));
            Assert.That(entity.FindProperty(nameof(Agent.Id))!.GetJsonPropertyName(), Is.EqualTo("id"));
            Assert.That(entity.FindProperty(nameof(Agent.FactoryId))!.GetJsonPropertyName(), Is.EqualTo(nameof(Agent.FactoryId)));
        });
    }

    [Test]
    public void CosmosModel_Factory_UsesProjectPartitionKeyAndProjectReference()
    {
        using var context = new DatabaseContext(new DbContextOptionsBuilder<DatabaseContext>()
            .UseCosmos("https://localhost:8081", Convert.ToBase64String(new byte[64]), "test").Options);
        var entity = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Factory))!;

        Assert.Multiple(() =>
        {
            Assert.That(entity.GetContainer(), Is.EqualTo("Factories"));
            Assert.That(entity.GetPartitionKeyPropertyNames(), Is.EqualTo(new[] { nameof(Factory.ProjectId) }));
            Assert.That(entity.FindPrimaryKey()!.Properties.Select(property => property.Name),
                Is.EqualTo(new[] { nameof(Factory.ProjectId), nameof(Factory.Id) }));
            Assert.That(entity.FindProperty(nameof(Factory.Id))!.GetJsonPropertyName(), Is.EqualTo("id"));
            Assert.That(entity.FindProperty(nameof(Factory.ProjectId))!.GetJsonPropertyName(), Is.EqualTo(nameof(Factory.ProjectId)));
        });
    }
}
