using System.Text.RegularExpressions;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using FluentAssertions;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// The platform's release — the compose file of tbgp-deploy, checked out beside this repository — runs the
/// infrastructure the local stack runs: each piece the same image at the same tag, so they move together. The AppHost's
/// model is built, never started; no stack and no Docker are needed.
/// </summary>
[TestFixture]
public sealed partial class ComposeSyncTests
{
    // The AppHost's resource and the compose file's service of each piece of infrastructure.
    private static readonly (string Resource, string Service)[] Infrastructure =
    [
        ("postgres", "postgres"),
        ("redis", "redis"),
        ("rabbitmq", "rabbitmq"),
        ("storage", "storage"),
        ("seq", "seq"),
    ];

    [Test]
    public async Task TheReleasesInfrastructure_ShouldRunTheLocalStacksImages()
    {
        var compose = ComposeImages(File.ReadAllLines(ComposeFile()));
        await using var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.TurnBasedGame_AppHost>();

        var mismatches = new List<string>();
        foreach (var (resourceName, service) in Infrastructure)
        {
            var resource = builder.Resources.Single(r => r.Name == resourceName);
            resource.TryGetLastAnnotation<ContainerImageAnnotation>(out var image).Should().BeTrue(resourceName);
            var local = $"{Unqualified(image!.Image)}:{image.Tag}";
            if (!compose.TryGetValue(service, out var released) || released != local)
            {
                mismatches.Add($"{service}: the release runs {released ?? "nothing"}, the local stack {local}");
            }
        }

        mismatches.Should().BeEmpty();
    }

    // The image of every service of the compose file, without its digest: "name:tag".
    private static Dictionary<string, string> ComposeImages(IEnumerable<string> lines)
    {
        var images = new Dictionary<string, string>();
        string? service = null;
        foreach (var line in lines)
        {
            if (ServiceLine().Match(line) is { Success: true } named)
            {
                service = named.Groups[1].Value;
            }
            else if (service is not null && ImageLine().Match(line) is { Success: true } image)
            {
                images[service] = image.Groups[1].Value;
            }
        }

        return images;
    }

    // Docker Hub's official images are "library/<name>" in the AppHost's model and "<name>" in the compose file.
    private static string Unqualified(string image) =>
        image.StartsWith("library/", StringComparison.Ordinal) ? image["library/".Length..] : image;

    private static string ComposeFile()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var file = Path.Combine(folder.FullName, "tbgp-deploy", "compose.yaml");
            if (File.Exists(file))
            {
                return file;
            }
        }

        throw new FileNotFoundException("tbgp-deploy is not checked out beside this repository: its compose.yaml was not found.");
    }

    [GeneratedRegex(@"^  ([a-z][a-z0-9-]*):\s*$")]
    private static partial Regex ServiceLine();

    [GeneratedRegex(@"^    image:\s*([^@\s]+)")]
    private static partial Regex ImageLine();
}
