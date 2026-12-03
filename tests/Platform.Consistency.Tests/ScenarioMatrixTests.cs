using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using NUnit.Framework.Interfaces;
using Platform.Shared.Contracts;
using TurnBasedGame.Contracts.ChatService;
using TurnBasedGame.IdentityService.Api.Operator;
using TurnBasedGame.IdentityService.Api.Pages;
using TurnBasedGame.NotificationService.Api.Hubs;
using TurnBasedGame.Platform.E2E.Tests;

namespace TurnBasedGame.Platform.Consistency.Tests;

/// <summary>
/// The scenario catalog against the running platform, both ways: every operation of a process's OpenAPI document is
/// served in some step, and a step that is done names only operations that exist (the Identity Service's account pages,
/// outside its document, by the paths it maps them on); a BFF's document names its own routes and every operation it
/// proxies, under the path the app calls — which a step's app calls (<see cref="ActionRow.Calls"/>) name, so the calls
/// are held to the BFF's document the same two ways; every push and every integration event of the code appears in a
/// step, and a step names only real ones; a journey names a real E2E test and real steps.
/// </summary>
[TestFixture]
public sealed class ScenarioMatrixTests
{
    private static readonly ScenarioCatalog Catalog = ScenarioCatalog.Load(Path.Combine(AppContext.BaseDirectory, "SCENARIOS.md"));

    private static readonly Dictionary<string, string> Documented = new()
    {
        ["identity"] = TestConfig.IdentityBaseUrl,
        ["chat"] = TestConfig.ChatBaseUrl,
        ["game"] = TestConfig.GameBaseUrl,
        ["notification"] = TestConfig.NotificationBaseUrl,
        ["user-bff"] = TestConfig.UserBffBaseUrl,
        ["admin-bff"] = TestConfig.AdminBffBaseUrl,
    };

    // Served outside any OpenAPI document: the OpenID Connect endpoints (the identity provider handles them ahead of
    // the endpoint routing) and the SignalR hub (a WebSocket, not an operation).
    private static readonly string[] OutsideDocuments = ["/connect/", "/hubs/"];

    // The Identity Service's account pages — forms a browser opens, not the API, so its document leaves them out: a step
    // names one by the very path the service maps it on.
    private static readonly HashSet<string> IdentityPages = typeof(PageLinks)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(field => field.IsLiteral)
        .Select(field => field.GetRawConstantValue())
        .OfType<string>()
        .Where(path => path.StartsWith('/'))
        .ToHashSet(StringComparer.Ordinal);

    private static readonly string[] Operations = ["get", "post", "put", "patch", "delete"];

    private static readonly Lazy<Task<HashSet<Endpoint>>> Documents = new(LoadDocumentsAsync);

    [Test]
    public void Catalog_ShouldReadWithoutProblems()
    {
        Catalog.Problems.ShouldBeNone();
        Catalog.Actions.Should().NotBeEmpty();
        Catalog.Journeys.Should().NotBeEmpty();
    }

    [Test]
    public void Rows_ShouldBeConsistent()
    {
        var problems = new List<string>();
        problems.AddRange(Duplicates(Catalog.Actions.Select(a => a.Id)).Select(id => $"{id}: the ID is used twice"));
        problems.AddRange(Duplicates(Catalog.Journeys.Select(j => j.Id)).Select(id => $"{id}: the ID is used twice"));
        problems.AddRange(Catalog.Actions.Where(a => a.Done && a.ProvenBy.Count == 0).Select(a => $"{a.Id}: done, but names no test"));
        problems.AddRange(Catalog.Actions.Where(a => a.Done && a.ServedBy.Count == 0 && a.Commands.Count == 0)
            .Select(a => $"{a.Id}: done, but served by nothing"));
        problems.AddRange(Catalog.Actions
            .SelectMany(a => a.ServedBy.Select(e => (a.Id, e)))
            .Where(x => !Documented.ContainsKey(x.e.Service))
            .Select(x => $"{x.Id}: unknown service \"{x.e.Service}\""));
        problems.ShouldBeNone();
    }

    [Test]
    public async Task EveryDocumentedOperation_ShouldServeAStep()
    {
        var documented = await Documents.Value;
        var served = Catalog.Actions.SelectMany(a => a.Calls.Concat(a.ServedBy)).ToHashSet();

        documented.Where(e => !served.Contains(e)).Select(e => e.ToString()).Order()
            .ShouldBeNone("an operation no step uses is a forgotten scenario or a dead endpoint");
    }

    [Test]
    public async Task EveryOperationOfADoneStep_ShouldExist()
    {
        var documented = await Documents.Value;
        var missing = Catalog.Actions
            .Where(a => a.Done)
            .SelectMany(a => a.Calls.Concat(a.ServedBy).Select(e => (a.Id, e)))
            .Where(x => Documented.ContainsKey(x.e.Service) && !OutsideDocuments.Any(x.e.Path.StartsWith))
            .Where(x => !(x.e.Service == "identity" && IdentityPages.Contains(x.e.Path)))
            .Where(x => !documented.Contains(x.e))
            .Select(x => $"{x.Id}: {x.e}");

        missing.ShouldBeNone("a step that is done is served by operations the platform has");
    }

    [Test]
    public void ProgramCommands_ShouldMatchTheCode_BothWays()
    {
        // The commands an operator runs a service's program with on the server, instead of starting it.
        ProgramCommand[] commands = [new("identity", RecoverAccountCommandLine.Flag)];
        var named = Catalog.Actions.SelectMany(a => a.Commands).ToHashSet();

        named.Where(c => !commands.Contains(c)).Select(c => c.ToString())
            .ShouldBeNone("a step names only commands a service's program takes");
        commands.Where(c => !named.Contains(c)).Select(c => c.ToString())
            .ShouldBeNone("every command of a service's program serves some step");
    }

    [Test]
    public void PushesAndEvents_ShouldMatchTheCode_BothWays()
    {
        var pushes = typeof(INotificationsClient).GetMethods().Select(m => m.Name).ToHashSet();
        var events = typeof(MessageSentEvent).Assembly.GetExportedTypes()
            .Where(t => t.IsSubclassOf(typeof(IntegrationEvent)))
            .Select(t => t.Name)
            .ToHashSet();

        var namedEvents = Catalog.Actions.SelectMany(a => a.Events).ToList();
        var namedPushes = namedEvents.SelectMany(e => e.Pushes).ToHashSet();

        namedEvents.Select(e => e.Event).Distinct().Where(e => !events.Contains(e))
            .ShouldBeNone("a step names only events the contracts package declares");
        events.Where(e => namedEvents.All(n => n.Event != e)).Order()
            .ShouldBeNone("every event of the contracts package is raised by some step");
        namedPushes.Where(p => !pushes.Contains(p))
            .ShouldBeNone("a step names only pushes the hub's client interface declares");
        pushes.Where(p => !namedPushes.Contains(p)).Order()
            .ShouldBeNone("every push of the hub reaches someone in some step");
    }

    [Test]
    public void Journeys_ShouldNameRealTestsAndSteps()
    {
        var ids = Catalog.Actions.Select(a => a.Id).ToHashSet();
        // A test of the E2E suite is any method NUnit builds tests from: [Test] and the parameterized ones ([TestCase],
        // [TestCaseSource]).
        var tests = typeof(ScenarioBase).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods()
                .Where(m => m.GetCustomAttributes().Any(a => a is ISimpleTestBuilder or ITestBuilder))
                .Select(m => $"{t.Name}.{m.Name}"))
            .ToHashSet();

        var problems = new List<string>();
        foreach (var journey in Catalog.Journeys)
        {
            if (!tests.Contains(journey.E2ETest))
            {
                problems.Add($"{journey.Id}: no E2E test {journey.E2ETest}");
            }

            problems.AddRange(journey.Steps.Where(s => !ids.Contains(s)).Select(s => $"{journey.Id}: no step {s}"));
        }

        problems.ShouldBeNone();
    }

    private static IEnumerable<string> Duplicates(IEnumerable<string> ids) =>
        ids.GroupBy(id => id).Where(g => g.Count() > 1).Select(g => g.Key);

    private static async Task<HashSet<Endpoint>> LoadDocumentsAsync()
    {
        using var http = new HttpClient(TestHttp.Handler()) { Timeout = TimeSpan.FromSeconds(10) };
        var endpoints = new HashSet<Endpoint>();
        foreach (var (service, baseUrl) in Documented)
        {
            using var document = JsonDocument.Parse(await http.GetStringAsync($"{baseUrl}/openapi/v1.json"));
            foreach (var path in document.RootElement.GetProperty("paths").EnumerateObject())
            {
                foreach (var operation in path.Value.EnumerateObject().Where(o => Operations.Contains(o.Name)))
                {
                    endpoints.Add(new Endpoint(service, operation.Name.ToUpperInvariant(), path.Name));
                }
            }
        }

        return endpoints;
    }
}
