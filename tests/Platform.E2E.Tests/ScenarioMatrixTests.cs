using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using NUnit.Framework.Interfaces;
using Platform.Shared.Contracts;
using TurnBasedGame.Contracts.ChatService;
using TurnBasedGame.NotificationService.Api.Hubs;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// The scenario catalog against the running platform, both ways: every operation of a process's OpenAPI document is
/// served in some step, and a step that is done names only operations that exist; every push and every integration
/// event of the code appears in a step, and a step names only real ones; a journey names a real E2E test and real steps.
/// What a proxy forwards is not read here: the BFFs' documents hold only their own endpoints, and the E2E journeys prove
/// the forwarding.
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
    // the endpoint routing) and the SignalR hub (a WebSocket, not an operation); the object store has no document.
    private static readonly string[] OutsideDocuments = ["/connect/", "/hubs/"];
    private static readonly HashSet<string> WithoutDocument = ["minio"];

    private static readonly string[] Operations = ["get", "post", "put", "patch", "delete"];

    private static readonly Lazy<Task<HashSet<Endpoint>>> Documents = new(LoadDocumentsAsync);

    [Test]
    public void Catalog_ShouldReadWithoutProblems()
    {
        Catalog.Problems.Should().BeEmpty();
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
        problems.AddRange(Catalog.Actions.Where(a => a.Done && a.ServedBy.Count == 0).Select(a => $"{a.Id}: done, but served by nothing"));
        problems.AddRange(Catalog.Actions
            .SelectMany(a => a.ServedBy.Select(e => (a.Id, e)))
            .Where(x => !Documented.ContainsKey(x.e.Service) && !WithoutDocument.Contains(x.e.Service))
            .Select(x => $"{x.Id}: unknown service \"{x.e.Service}\""));
        problems.Should().BeEmpty();
    }

    [Test]
    public async Task EveryDocumentedOperation_ShouldServeAStep()
    {
        var documented = await Documents.Value;
        var served = Catalog.Actions.SelectMany(a => a.ServedBy).ToHashSet();

        documented.Where(e => !served.Contains(e)).Select(e => e.ToString()).Order()
            .Should().BeEmpty("an operation no step uses is a forgotten scenario or a dead endpoint");
    }

    [Test]
    public async Task EveryOperationOfADoneStep_ShouldExist()
    {
        var documented = await Documents.Value;
        var missing = Catalog.Actions
            .Where(a => a.Done)
            .SelectMany(a => a.ServedBy.Select(e => (a.Id, e)))
            .Where(x => Documented.ContainsKey(x.e.Service) && !OutsideDocuments.Any(x.e.Path.StartsWith))
            .Where(x => !documented.Contains(x.e))
            .Select(x => $"{x.Id}: {x.e}");

        missing.Should().BeEmpty("a step that is done is served by operations the platform has");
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
            .Should().BeEmpty("a step names only events the contracts package declares");
        events.Where(e => namedEvents.All(n => n.Event != e)).Order()
            .Should().BeEmpty("every event of the contracts package is raised by some step");
        namedPushes.Where(p => !pushes.Contains(p))
            .Should().BeEmpty("a step names only pushes the hub's client interface declares");
        pushes.Where(p => !namedPushes.Contains(p)).Order()
            .Should().BeEmpty("every push of the hub reaches someone in some step");
    }

    [Test]
    public void Journeys_ShouldNameRealTestsAndSteps()
    {
        var ids = Catalog.Actions.Select(a => a.Id).ToHashSet();
        // A test is any method NUnit builds tests from: [Test] and the parameterized ones ([TestCase], [TestCaseSource]).
        var tests = typeof(ScenarioMatrixTests).Assembly.GetTypes()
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

        problems.Should().BeEmpty();
    }

    private static IEnumerable<string> Duplicates(IEnumerable<string> ids) =>
        ids.GroupBy(id => id).Where(g => g.Count() > 1).Select(g => g.Key);

    private static async Task<HashSet<Endpoint>> LoadDocumentsAsync()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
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
