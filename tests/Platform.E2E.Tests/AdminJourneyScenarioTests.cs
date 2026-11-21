using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>What an admin does through the admin app, seen by the players; and the overview of the whole platform.</summary>
[TestFixture]
public sealed class AdminJourneyScenarioTests : ScenarioBase
{
    [Test]
    public async Task AnAdmin_EndsAGameWithAVerdict_AndReopensIt()
    {
        TestLog.Scenario("admin-journey: force-finish and rollback");

        TestLog.Step(1, 4, "alice and bob play two turns");
        var aliceEmail = $"alice-{RunId}@test.com";
        var bobEmail = $"bob-{RunId}@test.com";
        var aliceId = await RegisterPlayerAsync(aliceEmail, "alice");
        var bobId = await RegisterPlayerAsync(bobEmail, "bob");
        using var alice = await LoginAsync(aliceEmail);
        using var bob = await LoginAsync(bobEmail);
        using var admin = await LoginAdminAsync(await RegisterAdminAsync("admin"));
        var sessionId = await StartGameAsync(alice, bob, bobId);
        await MakeTurnAsync(alice, sessionId, "EndTurn");
        await MakeTurnAsync(bob, sessionId, "EndTurn");

        TestLog.Step(2, 4, "the admin sees both turns");
        var history = await ReadOkAsync<SessionHistory>(await admin.GetAsync($"/api/admin/sessions/{sessionId}/history"));
        history.Turns.Items.Should().HaveCount(2);

        TestLog.Step(3, 4, "the admin ends the game, awarding it to alice");
        await EnsureOkAsync(await admin.PostAsJsonAsync(
            $"/api/admin/sessions/{sessionId}/force-finish", new { endKind = "Decided", winnerId = aliceId }));
        var finished = await ReadSessionAsync(bob, sessionId);
        finished.Status.Should().Be("Finished");
        finished.EndKind.Should().Be("Decided");

        TestLog.Step(4, 4, "the admin rolls it back to after alice's turn: bob is to move again");
        await EnsureOkAsync(await admin.PostAsJsonAsync(
            $"/api/admin/sessions/{sessionId}/rollback", new { targetStepNumber = 1 }));
        var reopened = await ReadSessionAsync(alice, sessionId);
        reopened.Status.Should().Be("InProgress");
        reopened.EndKind.Should().BeNull();
        reopened.CurrentStepNumber.Should().Be(1);
        reopened.CurrentTurnParticipantId.Should().Be(bobId);
    }

    [Test]
    public async Task TheSystemsOverview_CoversEveryComponent()
    {
        TestLog.Scenario("admin-journey: systems overview");

        TestLog.Step(1, 2, "the admin reads the overview: every component ready, with its version and its revision");
        var email = await RegisterAdminAsync("admin");
        using var admin = await LoginAdminAsync(email);
        var overview = await ReadOkAsync<SystemsOverview>(await admin.GetAsync("/api/admin/systems"));
        overview.Components.Should().HaveCount(6);
        overview.Components.Should().OnlyContain(component => component.Health == "Ready" && component.Version != null);
        overview.Degraded.Should().BeFalse();
        overview.Components
            .Where(component => string.IsNullOrWhiteSpace(Revision(component)))
            .Select(component => component.Name)
            .ShouldBeNone("every build names what it was built from: the commit, or local for a working tree");

        TestLog.Step(2, 2, "the player's app shows the same platform version: the release gives both BFFs one");
        using var player = await LoginAsync(email);
        var release = await ReadOkAsync<PlatformRelease>(await player.GetAsync("/api/platform/version"));
        overview.PlatformVersion.Should().NotBeNullOrWhiteSpace();
        release.PlatformVersion.Should().Be(overview.PlatformVersion);
    }

    private static string? Revision(Component component) =>
        component.Version is { } version && version.TryGetProperty("commit", out var commit) ? commit.GetString() : null;

    private sealed record SessionHistory(Page<JsonElement> Turns);

    private sealed record SystemsOverview(string PlatformVersion, List<Component> Components, bool Degraded);

    private sealed record PlatformRelease(string PlatformVersion);

    private sealed record Component(string Name, JsonElement? Version, string Health);
}
