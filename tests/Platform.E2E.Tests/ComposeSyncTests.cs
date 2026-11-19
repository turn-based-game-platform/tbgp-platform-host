using System.Text.RegularExpressions;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// The platform's release — tbgp-deploy, checked out beside this repository — runs what the local stack runs: each
/// piece of infrastructure the same image at the same tag, and each process with the keys of the environment the
/// AppHost gives it, so they move together. The AppHost's model is built, never started; no stack and no Docker are
/// needed.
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

    // The AppHost's project and the release's environment file of each .NET process.
    private static readonly (string Resource, string File)[] Processes =
    [
        ("identity", "identity.json"),
        ("chat", "chat.json"),
        ("game", "game.json"),
        ("notification", "notification.json"),
        ("user-bff", "user-bff.json"),
        ("admin-bff", "admin-bff.json"),
    ];

    // The keys only the release's environment holds, by their prefix, each with its reason.
    private static readonly (string Prefix, string Reason)[] ReleaseOnly =
    [
        ("ForwardedHeaders:", "the release's edge is the one proxy the processes trust; the local stack has none"),
    ];

    [Test]
    public async Task TheReleasesInfrastructure_ShouldRunTheLocalStacksImages()
    {
        var compose = ComposeImages(File.ReadAllLines(DeployFile("compose.yaml")));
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

        mismatches.ShouldBeNone();
    }

    [Test]
    public async Task TheReleasesEnvironmentFiles_ShouldHoldTheKeysTheLocalStackGives()
    {
        await using var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.TurnBasedGame_AppHost>();

        var mismatches = new List<string>();
        foreach (var (resourceName, file) in Processes)
        {
            var process = builder.Resources.OfType<ProjectResource>().Single(r => r.Name == resourceName);
            // Publish: the values that are addresses of other resources stay expressions, so nothing has to run.
            var variables = await process.GetEnvironmentVariableValuesAsync(DistributedApplicationOperation.Publish);
            // A setting is a section's key ("Section__Key"); the variables of Aspire's own are flat — the launch profile,
            // OpenTelemetry's switches, the connection properties of a reference (REDIS_HOST, DEFAULT_URI).
            var local = variables.Keys
                .Where(key => key.Contains("__", StringComparison.Ordinal))
                .Select(key => key.Replace("__", ":", StringComparison.Ordinal))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var released = EnvironmentFileKeys(DeployFile("environment", file));

            var releaseOnly = released.Except(local, StringComparer.OrdinalIgnoreCase)
                .Where(key => !ReleaseOnly.Any(only => key.StartsWith(only.Prefix, StringComparison.OrdinalIgnoreCase)))
                .Order().ToList();
            var localOnly = local.Except(released, StringComparer.OrdinalIgnoreCase).Order().ToList();
            if (releaseOnly.Count > 0)
            {
                mismatches.Add($"{resourceName}: only the release gives {string.Join(", ", releaseOnly)}");
            }

            if (localOnly.Count > 0)
            {
                mismatches.Add($"{resourceName}: only the local stack gives {string.Join(", ", localOnly)}");
            }
        }

        mismatches.ShouldBeNone();
    }

    // Every key an environment file sets, as the configuration reads it ("Section:Key", an array's item by its index).
    private static HashSet<string> EnvironmentFileKeys(string file) =>
        new ConfigurationBuilder().AddJsonFile(file).Build().AsEnumerable()
            .Where(pair => pair.Value is not null)
            .Select(pair => pair.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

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

    // A file of tbgp-deploy, by its path in that repository.
    private static string DeployFile(params string[] path)
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var file = Path.Combine([folder.FullName, "tbgp-deploy", .. path]);
            if (File.Exists(file))
            {
                return file;
            }
        }

        throw new FileNotFoundException(
            $"tbgp-deploy is not checked out beside this repository: its {string.Join('/', path)} was not found.");
    }

    [GeneratedRegex(@"^  ([a-z][a-z0-9-]*):\s*$")]
    private static partial Regex ServiceLine();

    [GeneratedRegex(@"^    image:\s*([^@\s]+)")]
    private static partial Regex ImageLine();
}
