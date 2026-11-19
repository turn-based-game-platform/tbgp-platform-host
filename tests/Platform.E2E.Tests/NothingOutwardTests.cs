using System.Text.Json;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// The running platform sends nothing outward but what the product needs. The one piece of it that could call out by
/// itself — the log viewer's update checks and reports, settings kept in its own data — has them off, in the local stack
/// and in the release alike: the default of its image, read here, so a new version that turns one on is seen.
/// </summary>
[TestFixture]
public sealed partial class NothingOutwardTests
{
    // Seq's settings that call outward: its update checks and its telemetry.
    private static readonly string[] OutwardSettings =
        ["CheckForUpdates", "CheckForPackageUpdates", "IsErrorTelemetryEnabled", "IsUsageTelemetryEnabled"];

    [Test]
    public async Task TheLogViewer_ShouldNeitherCheckForUpdatesNorReport()
    {
        using var seq = new HttpClient(TestHttp.Handler()) { BaseAddress = new Uri(TestConfig.SeqBaseUrl + "/") };
        using var resources = JsonDocument.Parse(await seq.GetStringAsync("api/settings/resources"));
        var links = resources.RootElement.GetProperty("Links");

        var switchedOn = new List<string>();
        foreach (var name in OutwardSettings)
        {
            // A link is a URI template; the setting itself is its path without the parameters.
            var path = UriTemplateParameters().Replace(links.GetProperty(name).GetString()!, string.Empty);
            using var setting = JsonDocument.Parse(await seq.GetStringAsync(path));
            if (setting.RootElement.GetProperty("Value").ValueKind != JsonValueKind.False)
            {
                switchedOn.Add(name);
            }
        }

        switchedOn.ShouldBeNone();
    }

    [GeneratedRegex(@"\{[^}]*\}")]
    private static partial Regex UriTemplateParameters();
}
