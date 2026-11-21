using System.Text.Json;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// The running platform sends nothing outward but what the product needs. The one piece of it whose own settings could
/// call out — the log viewer's update checks and reports, kept in its data with its vendor's defaults — has them all
/// off, in the local stack and in the release alike, so a new version that turns one on is seen. (In the release Seq
/// has no route out besides: it sits on the internal network alone.)
/// </summary>
[TestFixture]
public sealed partial class NothingOutwardTests
{
    // Seq's settings that call outward one each: its update checks and its telemetry.
    private static readonly string[] OutwardSettings =
        ["CheckForUpdates", "CheckForPackageUpdates", "IsErrorTelemetryEnabled", "IsUsageTelemetryEnabled"];

    // Its reports of its own errors and its usage: one resource of several switches, every one of them off.
    private const string Reporting = "InternalErrorReporting";

    [Test]
    public async Task TheLogViewer_ShouldNeitherCheckForUpdatesNorReport()
    {
        using var seq = new HttpClient(TestHttp.Handler()) { BaseAddress = new Uri(TestConfig.SeqBaseUrl + "/") };
        using var resources = JsonDocument.Parse(await seq.GetStringAsync("api/settings/resources"));
        var links = resources.RootElement.GetProperty("Links");

        var switchedOn = new List<string>();
        foreach (var name in OutwardSettings)
        {
            using var setting = JsonDocument.Parse(await seq.GetStringAsync(Path(links, name)));
            if (setting.RootElement.GetProperty("Value").ValueKind != JsonValueKind.False)
            {
                switchedOn.Add(name);
            }
        }

        using var reporting = JsonDocument.Parse(await seq.GetStringAsync(Path(links, Reporting)));
        switchedOn.AddRange(reporting.RootElement.EnumerateObject()
            .Where(property => property.Value.ValueKind == JsonValueKind.True)
            .Select(property => $"{Reporting}.{property.Name}"));

        switchedOn.ShouldBeNone();
    }

    // A link is a URI template; the resource itself is its path without the parameters.
    private static string Path(JsonElement links, string name) =>
        UriTemplateParameters().Replace(links.GetProperty(name).GetString()!, string.Empty);

    [GeneratedRegex(@"\{[^}]*\}")]
    private static partial Regex UriTemplateParameters();
}
