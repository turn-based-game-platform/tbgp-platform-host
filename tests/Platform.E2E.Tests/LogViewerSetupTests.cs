using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// The log viewer is set up as code — the release's templates, imported by the stack's one-shot setup: it holds the
/// platform's signals, workspace and dashboards once each however many starts imported them, its signals find the
/// platform's lines, and it keeps those lines and the metrics as long as the platform says and no policy besides. Every
/// process ships its spans and metrics there.
/// </summary>
[TestFixture]
public sealed class LogViewerSetupTests
{
    // The groups of the platform's signals, the name of its workspace and its dashboards: the lines' and the load's.
    private static readonly string[] SignalGroups = ["Service", "Layer", "Kind", "Level"];
    private const string ServiceGroup = "Service";
    private const string Platform = "Platform";
    private const string Load = "Load";

    // How long each line is kept: below Information a day, Information and a span that ended well 14 days (the request
    // lines, the client's address among them), everything else 30 days — never longer; the metrics 14 days.
    private static readonly string[] Retention =
        ["1.00:00:00 Below Information", "14.00:00:00 Information", "30.00:00:00 everything", "14.00:00:00 metrics"];

    // A service signal finds a process by the name its lines and its spans carry: "Application = '…' or …".
    private static readonly Regex ProcessOfASignal = new("Application\\s*==?\\s*'(?<name>[^']+)'", RegexOptions.CultureInvariant);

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
        problems.AddRange(Once(workspaces, "workspace", Platform));
        problems.AddRange(Once(dashboards, "dashboard", Platform));
        problems.AddRange(Once(dashboards, "dashboard", Load));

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
            var lines = policy.GetProperty("DataSource").GetString() == MetricsSource ? "metrics"
                : removed.ValueKind == JsonValueKind.Null ? "everything"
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

    [Test]
    public async Task EveryProcess_ShouldShipItsSpansAndMetrics()
    {
        using var seq = Seq();
        using var signals = await ReadAsync(seq, "api/signals/?shared=true");
        var processes = Items(signals)
            .Where(signal => GroupOf(signal) == ServiceGroup)
            .Select(signal => ProcessOfASignal.Match(signal.GetProperty("Filters")[0].GetProperty("Filter").GetString()!))
            .Where(match => match.Success)
            .Select(match => match.Groups["name"].Value)
            .ToList();

        var silent = processes.Count == 0 ? [$"no process named by a signal of the group {ServiceGroup}"] : new List<string>();
        foreach (var process in processes)
        {
            using var spans = await ReadAsync(seq,
                $"api/events/?filter={Uri.EscapeDataString($"Has(@Start) and @Resource.service.name = '{process}'")}&count=1");
            if (spans.RootElement.GetArrayLength() == 0)
            {
                silent.Add($"{process} ships no span");
            }

            using var metrics = await ReadAsync(seq,
                $"api/data?q={Uri.EscapeDataString($"select count(*) from series where @Resource.service.name = '{process}'")}");
            if (metrics.RootElement.GetProperty("Rows")[0][0].GetInt64() == 0)
            {
                silent.Add($"{process} ships no metric");
            }
        }

        silent.ShouldBeNone();
    }

    // The data source of a retention policy that removes metrics; the lines' is the stream.
    private const string MetricsSource = "Series";

    private static HttpClient Seq() => new(TestHttp.Handler()) { BaseAddress = new Uri(TestConfig.SeqBaseUrl + "/") };

    private static async Task<JsonDocument> ReadAsync(HttpClient seq, string path) =>
        JsonDocument.Parse(await seq.GetStringAsync(path));

    private static IEnumerable<JsonElement> Items(JsonDocument list) => list.RootElement.EnumerateArray();

    private static string? GroupOf(JsonElement signal) => signal.GetProperty("ExplicitGroupName").GetString();

    // One of the platform's workspace and dashboards, there once.
    private static IEnumerable<string> Once(JsonDocument list, string kind, string title)
    {
        var count = Items(list).Count(item => item.GetProperty("Title").GetString() == title);
        return count == 1 ? [] : [$"the {kind} {title} is there {count} times"];
    }
}
