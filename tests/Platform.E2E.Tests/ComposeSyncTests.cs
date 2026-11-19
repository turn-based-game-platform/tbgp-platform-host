using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using YamlDotNet.RepresentationModel;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// The platform's release — tbgp-deploy, checked out beside this repository — runs what the local stack runs: each
/// piece of infrastructure the same image at the same tag with the same environment, and each process with the keys of
/// the environment the AppHost gives it, so they move together. The AppHost's model is built, never started; no stack
/// and no Docker are needed.
/// </summary>
[TestFixture]
public sealed class ComposeSyncTests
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

    // The credentials of the infrastructure, left out of the comparison of its environment: the release reads each from
    // a secret file of its own (Garage, which reads its keys from its environment only, from an environment file), the
    // local stack from a throwaway variable or a file it mounts — so their keys and values differ by design, and the
    // services signing in proves each is there.
    private static readonly Dictionary<string, string[]> Credentials = new()
    {
        ["postgres"] = ["POSTGRES_USER", "POSTGRES_PASSWORD", "POSTGRES_PASSWORD_FILE"],
        ["redis"] = ["REDIS_PASSWORD"],
        ["rabbitmq"] = ["RABBITMQ_DEFAULT_USER", "RABBITMQ_DEFAULT_PASS"],
        ["storage"] = ["GARAGE_DEFAULT_ACCESS_KEY", "GARAGE_DEFAULT_SECRET_KEY", "GARAGE_RPC_SECRET"],
    };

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
        var services = ComposeServices();
        await using var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.TurnBasedGame_AppHost>();

        var mismatches = new List<string>();
        foreach (var (resourceName, service) in Infrastructure)
        {
            var resource = builder.Resources.Single(r => r.Name == resourceName);
            resource.TryGetLastAnnotation<ContainerImageAnnotation>(out var image).Should().BeTrue(resourceName);
            var local = $"{Unqualified(image!.Image)}:{image.Tag}";
            // The release pins the digest too: "name:tag@sha256:…".
            var released = (Child(Service(services, service), "image") as YamlScalarNode)?.Value?.Split('@')[0];
            if (released != local)
            {
                mismatches.Add($"{service}: the release runs {released ?? "nothing"}, the local stack {local}");
            }
        }

        mismatches.ShouldBeNone();
    }

    [Test]
    public async Task TheReleasesInfrastructure_ShouldRunWithTheLocalStacksEnvironment()
    {
        var services = ComposeServices();
        await using var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.TurnBasedGame_AppHost>();

        var mismatches = new List<string>();
        foreach (var (resourceName, service) in Infrastructure)
        {
            var credentials = Credentials.GetValueOrDefault(service, []);
            var resource = builder.Resources.Single(r => r.Name == resourceName);
            var local = (await EnvironmentOf(resource))
                .Where(variable => !credentials.Contains(variable.Key))
                .ToDictionary();
            var released = ComposeEnvironment(Service(services, service))
                .Where(variable => !credentials.Contains(variable.Key))
                .ToDictionary();

            foreach (var key in local.Keys.Union(released.Keys).Order(StringComparer.Ordinal))
            {
                var inTheRelease = released.GetValueOrDefault(key);
                var inTheLocalStack = local.GetValueOrDefault(key);
                if (inTheRelease != inTheLocalStack)
                {
                    mismatches.Add($"{service}: {key} is {inTheRelease ?? "not set"} in the release, " +
                        $"{inTheLocalStack ?? "not set"} in the local stack");
                }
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
            var variables = await EnvironmentOf(process);
            // A process reads its settings by section only (a settings class per section), so a setting is a section's
            // key ("Section__Key"); a flat variable is the runtime's own, no setting — the environment's name, the launch
            // profile, OpenTelemetry's switches, the connection properties of a reference (REDIS_HOST, DEFAULT_URI).
            var local = variables.Keys
                .Where(key => key.Contains("__", StringComparison.Ordinal))
                .Select(key => key.Replace("__", ":", StringComparison.Ordinal))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var released = EnvironmentFileKeys(DeployFile("environment", file));

            var outsideASection = released.Where(key => !key.Contains(':', StringComparison.Ordinal)).Order().ToList();
            if (outsideASection.Count > 0)
            {
                mismatches.Add($"{resourceName}: the release's file holds keys outside a section, which no process reads: " +
                    string.Join(", ", outsideASection));
            }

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

    // The environment the AppHost gives a resource, as it would publish it: the values that are addresses of other
    // resources stay expressions ("{postgres-password.value}"), so nothing has to run.
    private static async Task<Dictionary<string, string>> EnvironmentOf(IResource resource)
    {
        var configuration = await ExecutionConfigurationBuilder.Create(resource)
            .WithEnvironmentVariablesConfig()
            .BuildAsync(
                new DistributedApplicationExecutionContext(DistributedApplicationOperation.Publish),
                NullLogger.Instance,
                CancellationToken.None);

        // A failure while gathering comes back in the result, not thrown: the environment would be compared in part.
        if (configuration.Exception is not null)
        {
            throw new InvalidOperationException(
                $"The AppHost's environment of {resource.Name} could not be read whole.", configuration.Exception);
        }

        return configuration.EnvironmentVariables.ToDictionary();
    }

    // Every key an environment file sets, as the configuration reads it ("Section:Key", an array's item by its index).
    private static HashSet<string> EnvironmentFileKeys(string file) =>
        new ConfigurationBuilder().AddJsonFile(file).Build().AsEnumerable()
            .Where(pair => pair.Value is not null)
            .Select(pair => pair.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    // The services of the compose file, as a YAML parser reads them.
    private static YamlMappingNode ComposeServices()
    {
        var yaml = new YamlStream();
        using (var reader = File.OpenText(DeployFile("compose.yaml")))
        {
            yaml.Load(reader);
        }

        return (YamlMappingNode)((YamlMappingNode)yaml.Documents[0].RootNode)["services"];
    }

    private static YamlMappingNode Service(YamlMappingNode services, string name) =>
        Child(services, name) as YamlMappingNode
        ?? throw new InvalidOperationException($"The release's compose file has no service {name}.");

    private static YamlNode? Child(YamlMappingNode node, string key) =>
        node.Children.TryGetValue(new YamlScalarNode(key), out var child) ? child : null;

    // A service's environment as its container gets it: its environment files (KEY=VALUE lines, each path relative to
    // the compose file's folder), then its own variables over them.
    private static Dictionary<string, string> ComposeEnvironment(YamlMappingNode service)
    {
        var folder = Path.GetDirectoryName(DeployFile("compose.yaml"))!;
        var environment = new Dictionary<string, string>(StringComparer.Ordinal);
        List<string> files = Child(service, "env_file") switch
        {
            null => [],
            YamlScalarNode file => [file.Value!],
            YamlSequenceNode list => [.. list.Children.Select(file => ((YamlScalarNode)file).Value!)],
            _ => throw new NotSupportedException("An env_file of the compose file is neither a path nor a list of paths."),
        };
        foreach (var line in files.SelectMany(file => File.ReadAllLines(Path.GetFullPath(file, folder))))
        {
            if (line.Length > 0 && !line.StartsWith('#') && line.Split('=', 2) is [var key, var value])
            {
                environment[key] = value;
            }
        }

        switch (Child(service, "environment"))
        {
            case null:
                break;
            case YamlMappingNode variables:
                foreach (var (key, value) in variables.Children)
                {
                    environment[((YamlScalarNode)key).Value!] = ((YamlScalarNode)value).Value!;
                }

                break;
            default:
                throw new NotSupportedException("An environment of the compose file is not a mapping.");
        }

        return environment;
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
}
