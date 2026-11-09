using FluentAssertions;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// A whole game across the services: the invite in the Chat Service, the session created in the Game Service through
/// the broker, then turns that pass from one player to the other until the game ends.
/// </summary>
[TestFixture]
public sealed class QuickGameScenarioTests : ScenarioBase
{
    [Test]
    public async Task AnAcceptedInvite_StartsAGame_WhoseTurnsAlternate_UntilItFinishes()
    {
        TestLog.Scenario("quick-game");

        TestLog.Step(1, 5, "register alice and bob, and sign them in");
        var aliceEmail = $"alice-{RunId}@test.com";
        var bobEmail = $"bob-{RunId}@test.com";
        var aliceId = await RegisterPlayerAsync(aliceEmail, "alice");
        var bobId = await RegisterPlayerAsync(bobEmail, "bob");
        using var alice = await LoginAsync(aliceEmail);
        using var bob = await LoginAsync(bobEmail);

        TestLog.Step(2, 5, "alice invites bob, bob accepts, the game starts on alice's turn");
        var sessionId = await StartGameAsync(alice, bob, bobId);
        var started = await ReadSessionAsync(alice, sessionId);
        started.Status.Should().Be("InProgress");
        started.CurrentTurnParticipantId.Should().Be(aliceId);

        TestLog.Step(3, 5, "alice ends her turn, and it is bob's");
        await MakeTurnAsync(alice, sessionId, "EndTurn");
        var afterAlice = await ReadSessionAsync(bob, sessionId);
        afterAlice.CurrentTurnParticipantId.Should().Be(bobId);
        afterAlice.CurrentStepNumber.Should().Be(started.CurrentStepNumber + 1);

        TestLog.Step(4, 5, "bob ends his turn, and it is alice's");
        await MakeTurnAsync(bob, sessionId, "EndTurn");
        (await ReadSessionAsync(alice, sessionId)).CurrentTurnParticipantId.Should().Be(aliceId);

        TestLog.Step(5, 5, "alice finishes the game");
        await MakeTurnAsync(alice, sessionId, "Finish");
        (await ReadSessionAsync(bob, sessionId)).Status.Should().Be("Finished");
    }
}
