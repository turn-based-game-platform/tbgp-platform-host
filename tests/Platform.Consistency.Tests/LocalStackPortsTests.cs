using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using NUnit.Framework;
using TurnBasedGame.Platform.E2E.Tests;

namespace TurnBasedGame.Platform.Consistency.Tests;

/// <summary>
/// The local stack's ports are pinned: the documents name them, a person opens them and the data volumes outlive a
/// restart. A port Aspire picks would be another one at every start. The AppHost's model is built, never started.
/// </summary>
[TestFixture]
public sealed class LocalStackPortsTests
{
    [Test]
    public async Task EveryPortOfTheLocalStack_ShouldBePinned()
    {
        await using var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.TurnBasedGame_AppHost>();

        builder.Resources
            .SelectMany(resource => resource.Annotations.OfType<EndpointAnnotation>()
                .Where(endpoint => endpoint.Port is null)
                .Select(endpoint => $"{resource.Name}: its {endpoint.Name} endpoint has no port of its own"))
            .ShouldBeNone();
    }
}
