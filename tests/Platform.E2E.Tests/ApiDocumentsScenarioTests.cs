using System.Net;
using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// The processes' API documents and their pages reach an operator on the machine alone: the release's edge routes them on
/// a port of its own, which it publishes on the loopback only — each process under a host of its own, the BFFs and the
/// identity provider under their apps' names, the other services under the player app's name with their own in front —
/// and the platform's port routes none of them, whatever the host. A BFF's page calls its API with the session a browser
/// signed in with on the platform's port: a cookie does not tell ports apart. Only the release has an edge: the local
/// stack publishes each process's document on the process's own port and names no port of the documents
/// (<c>E2E_API_DOCUMENTS</c>), so there is nothing to check there.
/// </summary>
[TestFixture]
public sealed class ApiDocumentsScenarioTests : ScenarioBase
{
    private const string DocumentPath = "/openapi/v1.json";
    private const string PagePath = "/scalar/v1";

    // The services whose hosts the documents' port knows under the player app's name; their API is called through a BFF.
    private static readonly string[] Services = ["chat", "game", "notification"];

    private Uri _documents = null!;

    [SetUp]
    public void TheDocumentsPort() =>
        _documents = TestConfig.ApiDocumentsBaseUrl is { } documents
            ? new Uri(documents)
            : throw new IgnoreException("No port of the API documents is named: only the release's edge has one.");

    [Test]
    public async Task EveryProcessesDocument_ShouldBeOnTheDocumentsPort_AndNoneOnThePlatforms()
    {
        using var browser = new HttpClient(TestHttp.Handler());
        var problems = new List<string>();

        foreach (var platform in Hosts())
        {
            var documents = OnTheDocumentsPort(platform);
            foreach (var path in new[] { DocumentPath, PagePath })
            {
                var routed = await browser.GetAsync(new Uri(documents, path));
                if (routed.StatusCode != HttpStatusCode.OK)
                {
                    problems.Add($"{documents}{path[1..]}: {(int)routed.StatusCode}, not the process's own");
                }

                var hidden = await browser.GetAsync(new Uri(platform, path));
                if (hidden.StatusCode != HttpStatusCode.NotFound)
                {
                    problems.Add($"{platform}{path[1..]}: {(int)hidden.StatusCode} on the platform's port");
                }
            }

            using var document = JsonDocument.Parse(await browser.GetStringAsync(new Uri(documents, DocumentPath)));
            if (!document.RootElement.TryGetProperty("openapi", out _))
            {
                problems.Add($"{documents}{DocumentPath[1..]}: not an OpenAPI document");
            }
        }

        problems.ShouldBeNone();
    }

    [Test]
    public async Task ABffsPage_ShouldCallItsApi_WithTheSessionOfThePlatformsPort_AndAServicesNone()
    {
        TestLog.Step(1, 2, "a player signs in to the player app on the platform's port");
        var email = $"documents-{RunId}@test.com";
        await RegisterPlayerAsync(email, "documents");
        using var player = await LoginAsync(email);

        TestLog.Step(2, 2, "the same browser calls the app's API from the documents' port: answered; a service's host: none");
        var called = await player.GetAsync(new Uri(OnTheDocumentsPort(new Uri(TestConfig.UserBffBaseUrl)), "/api/platform/version"));
        called.StatusCode.Should().Be(HttpStatusCode.OK, await called.Content.ReadAsStringAsync());
        var notRouted = await player.GetAsync(new Uri(OnTheDocumentsPort(ServiceHost(Services[0])), "/api/platform/version"));
        notRouted.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // Each process's host on the platform's port: the apps' as the suite reaches them, the services' under the player app's.
    private static IEnumerable<Uri> Hosts() =>
        new[] { TestConfig.UserBffBaseUrl, TestConfig.AdminBffBaseUrl, TestConfig.IdentityBaseUrl }
            .Select(address => new Uri(address))
            .Concat(Services.Select(ServiceHost));

    private static Uri ServiceHost(string service)
    {
        var app = new Uri(TestConfig.UserBffBaseUrl);
        return new UriBuilder(app) { Host = $"{service}.{app.Host}" }.Uri;
    }

    private Uri OnTheDocumentsPort(Uri host) => new UriBuilder(host) { Port = _documents.Port }.Uri;
}
