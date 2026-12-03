using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// The log viewer is set up as code — the release's templates, imported by the stack's one-shot setup: it holds the
/// platform's signals, workspace and dashboard once each however many starts imported them, its signals find the
/// platform's lines, and it keeps those lines as long as the platform says and no policy besides.
/// </summary>
[TestFixture]
public sealed class LogViewerSetupTests
{
    // The groups of the platform's signals and the name of its workspace and its dashboard.
    private static readonly string[] SignalGroups = ["Service", "Layer", "Kind", "Level"];
    private const string ServiceGroup = "Service";
    private const string Platform = "Platform";

    // How long each line is kept: below Information a day, Information 14 days (the request lines, the client's address
    // among them), everything else 30 days — never longer.
    private static readonly string[] Retention =
        ["1.00:00:00 Below Information", "14.00:00:00 Information", "30.00:00:00 everything"];

    [Test]
    public async Task TheLogViewer_ShouldHoldItsSetupOnce()
    {
        using var seq = Seq();
        using var signals = await ReadAsync(seq, "api/signals/?shared=true");
        using var workspaces = await ReadAsync(seq, "api/workspaces/?shared=true");
        using var dashboards = await ReadAsync(seq, "api/dashboards/?shared=true");

        var titles = Items(signals).Select(signal => signal.GetProperty("Title").GetString()!).ToList();
        var problems = titles.GroupBy(title => title).Where(same => same.Count() > 1)
            .Select(same => $"the signal {same.Key} is there {same.Count()} times").ToList();
        problems.AddRange(SignalGroups
            .Where(group => !Items(signals).Any(signal => GroupOf(signal) == group))
            .Select(group => $"no signal of the group {group}"));
        problems.AddRange(Once(workspaces, "workspace"));
        problems.AddRange(Once(dashboards, "dashboard"));

        problems.ShouldBeNone();
    }

    [Test]
    public async Task TheLogViewer_ShouldKeepTheLinesAsLongAsThePlatformSays()
    {
        using var seq = Seq();
        using var signals = await ReadAsync(seq, "api/signals/?shared=true");
        using var policies = await ReadAsync(seq, "api/retentionpolicies/");
        var signalTitles = Items(signals).ToDictionary(
            signal => signal.GetProperty("Id").GetString()!, signal => signal.GetProperty("Title").GetString()!);

        var retention = Items(policies).Select(policy =>
        {
            var removed = policy.GetProperty("RemovedSignalExpression");
            var lines = removed.ValueKind == JsonValueKind.Null
                ? "everything"
                : signalTitles.GetValueOrDefault(removed.GetProperty("SignalId").GetString()!, "an unknown signal");
            return $"{policy.GetProperty("RetentionTime").GetString()} {lines}";
        });

        retention.Should().BeEquivalentTo(Retention);
    }

    [Test]
    public async Task EveryServicesSignal_ShouldFindItsLines()
    {
        using var seq = Seq();
        using var signals = await ReadAsync(seq, "api/signals/?shared=true");

        var services = Items(signals).Where(signal => GroupOf(signal) == ServiceGroup).ToList();
        var silent = services.Count == 0 ? [$"no signal of the group {ServiceGroup}"] : new List<string>();
        foreach (var signal in services)
        {
            using var lines = await ReadAsync(seq, $"api/events/?signal={signal.GetProperty("Id").GetString()}&count=1");
            if (lines.RootElement.GetArrayLength() == 0)
            {
                silent.Add($"the signal {signal.GetProperty("Title").GetString()} finds no line");
            }
        }

        silent.ShouldBeNone();
    }

    private static HttpClient Seq() => new(TestHttp.Handler()) { BaseAddress = new Uri(TestConfig.SeqBaseUrl + "/") };

    private static async Task<JsonDocument> ReadAsync(HttpClient seq, string path) =>
        JsonDocument.Parse(await seq.GetStringAsync(path));

    private static IEnumerable<JsonElement> Items(JsonDocument list) => list.RootElement.EnumerateArray();

    private static string? GroupOf(JsonElement signal) => signal.GetProperty("ExplicitGroupName").GetString();

    // The platform's workspace or dashboard, there once.
    private static IEnumerable<string> Once(JsonDocument list, string kind)
    {
        var count = Items(list).Count(item => item.GetProperty("Title").GetString() == Platform);
        return count == 1 ? [] : [$"the {kind} {Platform} is there {count} times"];
    }
}
