using System.Globalization;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using TurnBasedGame.IdentityService.Application.Avatars;
using TurnBasedGame.Platform.E2E.Tests;
using YamlDotNet.RepresentationModel;

namespace TurnBasedGame.Platform.Consistency.Tests;

/// <summary>
/// The platform's release — tbgp-deploy, checked out beside this repository — runs what the local stack runs: each
/// piece of infrastructure the same image at the same tag with the same environment, and each process with the keys of
/// the environment the AppHost gives it, so they move together. The AppHost's model is built, never started; no stack
/// and no Docker are needed.
/// </summary>
[TestFixture]
public sealed class ComposeSyncTests
{
    private static readonly (string Resource, string Service)[] Infrastructure =
    [
        ("postgres", "postgres"),
        ("redis", "redis"),
        ("rabbitmq", "rabbitmq"),
        ("storage", "storage"),
        ("seq", "seq"),
        ("seq-setup", "seq-setup"),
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

    // The AppHost's project, the compose file's service and the release's environment file of each .NET process.
    private static readonly (string Resource, string Service, string File)[] Processes =
    [
        ("identity", "identity", "identity.json"),
        ("chat", "chat", "chat.json"),
        ("game", "game", "game.json"),
        ("notification", "notification", "notification.json"),
        ("user-bff", "user-bff", "user-bff.json"),
        ("admin-bff", "admin-bff", "admin-bff.json"),
    ];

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
    public async Task TheReleasesProcesses_ShouldGetTheKeysTheLocalStackGives()
    {
        var compose = ComposeFile();
        var services = (YamlMappingNode)compose["services"];
        // What every .NET process of the release shares (Production, the server's processor count). A service that sets
        // variables of its own replaces it whole unless it merges it in again — and the loss would go unseen.
        var shared = Entries(Child(compose, SharedDotnetEnvironment) as YamlMappingNode
                ?? throw new InvalidOperationException($"The release's compose file has no mapping {SharedDotnetEnvironment}."))
            .ToDictionary(variable => variable.Key, variable => ((YamlScalarNode)variable.Value).Value);
        await using var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.TurnBasedGame_AppHost>();

        var mismatches = new List<string>();
        foreach (var (resourceName, service, file) in Processes)
        {
            var process = builder.Resources.OfType<ProjectResource>().Single(r => r.Name == resourceName);
            var local = Settings(await EnvironmentOf(process));
            // The release gives a process its environment file (the deployment's) and its compose variables (the
            // release's own, such as the platform's version).
            var composeEnvironment = ComposeEnvironment(Service(services, service));
            var inTheFile = EnvironmentFileKeys(DeployFile("environment", file));
            var inTheComposeFile = Settings(composeEnvironment);
            var released = inTheFile.Union(inTheComposeFile, StringComparer.OrdinalIgnoreCase).ToHashSet(StringComparer.OrdinalIgnoreCase);

            var withoutTheShared = shared
                .Where(variable => composeEnvironment.GetValueOrDefault(variable.Key) != variable.Value)
                .Select(variable => variable.Key).Order().ToList();
            if (withoutTheShared.Count > 0)
            {
                mismatches.Add($"{resourceName}: runs without the shared .NET environment's {string.Join(", ", withoutTheShared)}");
            }

            var outsideASection = inTheFile.Where(key => !key.Contains(':', StringComparison.Ordinal)).Order().ToList();
            if (outsideASection.Count > 0)
            {
                mismatches.Add($"{resourceName}: the release's file holds keys outside a section, which no process reads: " +
                    string.Join(", ", outsideASection));
            }

            // The environment file is a process's last configuration layer: a key there would silently win over the
            // compose file's.
            var givenTwice = inTheFile.Intersect(inTheComposeFile, StringComparer.OrdinalIgnoreCase).Order().ToList();
            if (givenTwice.Count > 0)
            {
                mismatches.Add($"{resourceName}: both its environment file and the compose file give {string.Join(", ", givenTwice)}");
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

    [Test]
    public async Task TheAccessTokensLifetime_ShouldBeTheOneTheE2ESuiteWaitsOut()
    {
        const string Key = "Auth:AccessTokenLifetime";
        await using var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.TurnBasedGame_AppHost>();
        var identity = builder.Resources.OfType<ProjectResource>().Single(r => r.Name == "identity");
        var local = (await EnvironmentOf(identity)).GetValueOrDefault(Key.Replace(":", "__", StringComparison.Ordinal));
        var released = new ConfigurationBuilder().AddJsonFile(DeployFile("environment", "identity.json")).Build()[Key];

        // The suite waits a token out by its own constant: a token living longer would still be valid after the wait, and
        // a refresh that never happened would pass for one that did.
        var mismatches = new List<string>();
        foreach (var (stack, value) in new[] { ("the local stack", local), ("the release on localhost", released) })
        {
            if (!TimeSpan.TryParse(value, CultureInfo.InvariantCulture, out var lifetime)
                || lifetime != TestConfig.AccessTokenLifetime)
            {
                mismatches.Add($"{stack} gives {Key} {value ?? "nothing"}, the E2E suite waits out {TestConfig.AccessTokenLifetime}");
            }
        }

        mismatches.ShouldBeNone();
    }

    // Garage reads its settings from a file, which no environment holds: the release's file is the local stack's, all but
    // the RPC secret — a credential, the local one in the file, a deployment's in its environment file.
    [Test]
    public async Task TheReleasesObjectStorage_ShouldRunWithTheLocalStacksSettings()
    {
        await using var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.TurnBasedGame_AppHost>();
        var mounted = builder.Resources.Single(r => r.Name == "storage").Annotations.OfType<ContainerMountAnnotation>()
            .Single(mount => mount.Target == "/etc/garage.toml");
        var local = GarageSettings(mounted.Source!);
        var released = GarageSettings(DeployFile("config", "garage", "garage.toml"));
        local.Remove("rpc_secret").Should().BeTrue("the local stack's file holds its throwaway RPC secret");

        local.Keys.Union(released.Keys)
            .Where(key => local.GetValueOrDefault(key) != released.GetValueOrDefault(key))
            .Select(key => $"{key}: the local stack {local.GetValueOrDefault(key) ?? "nothing"}, the release {released.GetValueOrDefault(key) ?? "nothing"}")
            .ShouldBeNone();
    }

    // The storage makes the one bucket of the platform at its start, and the Identity Service only finds it there: its key
    // may create none once a deploy is through. The bucket the storage makes is the one the service names.
    [Test]
    public async Task TheStoragesBucket_ShouldBeTheIdentityServicesOwn()
    {
        const string Key = "GARAGE_DEFAULT_BUCKET";
        await using var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.TurnBasedGame_AppHost>();
        var local = (await EnvironmentOf(builder.Resources.Single(r => r.Name == "storage"))).GetValueOrDefault(Key);
        var released = ComposeEnvironment(Service(ComposeServices(), "storage")).GetValueOrDefault(Key);

        new[] { ("the local stack", local), ("the release", released) }
            .Where(stack => stack.Item2 != IdentityStorage.Bucket)
            .Select(stack => $"{stack.Item1} makes the bucket {stack.Item2 ?? "none"}, the Identity Service's is {IdentityStorage.Bucket}")
            .ShouldBeNone();
    }

    // A store that keeps its data in memory does not see its container's limit: told none, it grows until the kernel
    // kills it. RabbitMQ counts its watermark against the memory it is told — the container's limit; Redis keeps its data
    // under its maxmemory, with room left for the fork that rewrites its append-only file, and past it sheds the keys that
    // expire soonest (the services' cache) — never one without an expiry (a key ring).
    [Test]
    public void TheReleasesStoresInMemory_ShouldKnowTheirContainersLimits()
    {
        var services = ComposeServices();
        var problems = new List<string>();

        var rabbitmq = Megabytes(Service(services, "rabbitmq"), "rabbitmq");
        var rabbitmqTold = ConfigValue(DeployFile("config", "rabbitmq", "10-memory.conf"), "total_memory_available_override_value");
        if (rabbitmqTold != $"{rabbitmq}MB")
        {
            problems.Add($"RabbitMQ is told {rabbitmqTold ?? "nothing"} where its container's limit is {rabbitmq}MB");
        }

        var redis = Megabytes(Service(services, "redis"), "redis");
        var redisConfig = DeployFile("config", "redis", "redis.conf");
        var maxmemory = ConfigValue(redisConfig, "maxmemory") is { } value && value.EndsWith("mb", StringComparison.Ordinal)
            ? int.Parse(value[..^2], CultureInfo.InvariantCulture)
            : (int?)null;
        if (maxmemory is null || maxmemory > redis * 2 / 3)
        {
            problems.Add($"Redis's maxmemory is {(maxmemory is null ? "not set in mb" : $"{maxmemory}mb")}, where its container's limit is {redis}MB: at most two thirds of it");
        }

        if (ConfigValue(redisConfig, "maxmemory-policy") != "volatile-ttl")
        {
            problems.Add("Redis sheds no key that expires soonest past its maxmemory (maxmemory-policy volatile-ttl)");
        }

        problems.ShouldBeNone();
    }

    // A container's memory limit in MB, as the compose file writes it ("128m").
    private static int Megabytes(YamlMappingNode service, string name) =>
        Child(service, "mem_limit") is YamlScalarNode { Value: { } limit } && limit.EndsWith('m')
            ? int.Parse(limit[..^1], CultureInfo.InvariantCulture)
            : throw new InvalidOperationException($"The release's {name} has no memory limit in MB.");

    // A setting of a store's configuration file: "key value" or "key = value" a line, comments aside.
    private static string? ConfigValue(string file, string key) =>
        File.ReadLines(file)
            .Select(line => line.Trim())
            .Where(line => !line.StartsWith('#') && line.StartsWith(key, StringComparison.Ordinal)
                && line.Length > key.Length && line[key.Length] is ' ' or '=')
            .Select(line => line[key.Length..].TrimStart(' ', '=').Trim())
            .FirstOrDefault();

    // A Garage file's settings by their section ("s3_api.s3_region"): a "key = value" a line, comments aside.
    private static Dictionary<string, string> GarageSettings(string file)
    {
        var settings = new Dictionary<string, string>();
        var section = string.Empty;
        foreach (var line in File.ReadLines(file).Select(line => line.Trim()).Where(line => line.Length > 0 && !line.StartsWith('#')))
        {
            if (line.StartsWith('['))
            {
                section = $"{line.Trim('[', ']')}.";
                continue;
            }

            var separator = line.IndexOf('=', StringComparison.Ordinal);
            settings[section + line[..separator].Trim()] = line[(separator + 1)..].Trim();
        }

        return settings;
    }

    // The environment the AppHost gives a resource, as it would publish it: the values taken from parameters and other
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

    // The settings among a process's variables, as the configuration reads them ("Section__Key" is "Section:Key"). A
    // process reads its settings by section only (a settings class per section), so a setting is a section's key; a flat
    // variable is the runtime's own, no setting — the environment's name, the launch profile, the processor count,
    // OpenTelemetry's switches, the connection properties of a reference (REDIS_HOST, DEFAULT_URI).
    private static HashSet<string> Settings(IReadOnlyDictionary<string, string> variables) =>
        variables.Keys
            .Where(key => key.Contains("__", StringComparison.Ordinal))
            .Select(key => key.Replace("__", ":", StringComparison.Ordinal))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    // Every key an environment file sets, as the configuration reads it ("Section:Key", an array's item by its index).
    private static HashSet<string> EnvironmentFileKeys(string file) =>
        new ConfigurationBuilder().AddJsonFile(file).Build().AsEnumerable()
            .Where(pair => pair.Value is not null)
            .Select(pair => pair.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    // The compose file, as a YAML parser reads it (an alias is the very node of its anchor).
    private static YamlMappingNode ComposeFile()
    {
        var yaml = new YamlStream();
        using (var reader = File.OpenText(DeployFile("compose.yaml")))
        {
            yaml.Load(reader);
        }

        return (YamlMappingNode)yaml.Documents[0].RootNode;
    }

    private static YamlMappingNode ComposeServices() => (YamlMappingNode)ComposeFile()["services"];

    private const string SharedDotnetEnvironment = "x-dotnet-environment";

    private static YamlMappingNode Service(YamlMappingNode services, string name) =>
        Child(services, name) as YamlMappingNode
        ?? throw new InvalidOperationException($"The release's compose file has no service {name}.");

    // A key of a mapping as Compose reads it: the mapping's own, or else one merged into it ("<<: *anchor", YAML's merge
    // key, which the compose file uses for what every .NET process shares) — the first merged mapping holding it wins.
    // The merge is shallow: a mapping's own "environment" replaces a merged one whole.
    private static YamlNode? Child(YamlMappingNode node, string key) =>
        node.Children.TryGetValue(new YamlScalarNode(key), out var child)
            ? child
            : Merged(node).Select(merged => Child(merged, key)).FirstOrDefault(found => found is not null);

    // The entries of a mapping as Compose reads them: the merged ones first, its own over them.
    private static IEnumerable<(string Key, YamlNode Value)> Entries(YamlMappingNode node) =>
        Merged(node).SelectMany(Entries).Concat(node.Children
            .Where(entry => !entry.Key.Equals(MergeKey))
            .Select(entry => (((YamlScalarNode)entry.Key).Value!, entry.Value)));

    // The mappings merged into a mapping: one ("<<: *a") or several ("<<: [*a, *b]").
    private static IEnumerable<YamlMappingNode> Merged(YamlMappingNode node) =>
        node.Children.TryGetValue(MergeKey, out var merged)
            ? merged switch
            {
                YamlMappingNode one => [one],
                YamlSequenceNode many => many.Children.Select(item => item as YamlMappingNode
                    ?? throw new NotSupportedException("A merge key of the compose file lists something other than a mapping.")),
                _ => throw new NotSupportedException("A merge key of the compose file names neither a mapping nor a list of them."),
            }
            : [];

    private static readonly YamlScalarNode MergeKey = new("<<");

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
                foreach (var (key, value) in Entries(variables))
                {
                    environment[key] = ((YamlScalarNode)value).Value!;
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
