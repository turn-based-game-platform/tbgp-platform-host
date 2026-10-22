using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// E2E scenario: a full quick game — invite → accept → EndTurn → EndTurn → Finish.
/// Verifies the Game Service turn state machine through the BFF.
/// </summary>
[TestFixture]
public sealed class QuickGameScenarioTests : ScenarioBase
{
    [Test]
    public async Task FullGame_EndTurn_EndTurn_Finish()
    {
        TestLog.Scenario("quick-game");

        // 1. Register + confirm two players.
        TestLog.Step(1, 7, "register + confirm alice and bob");
        var aliceId = await RegisterPlayerAsync($"alice-{RunId}@test.com", "Alice");
        var bobId = await RegisterPlayerAsync($"bob-{RunId}@test.com", "Bob");
        TestLog.Pass($"alice={aliceId}, bob={bobId}");

        // 2. Log both in.
        TestLog.Step(2, 7, "login alice and bob through BFF");
        using var alice = await LoginAsync($"alice-{RunId}@test.com");
        using var bob = await LoginAsync($"bob-{RunId}@test.com");
        TestLog.Pass("both logged in");

        // 3. Start conversation + invite + accept.
        TestLog.Step(3, 7, "start conversation, invite, accept");
        var start = await alice.PostAsJsonAsync("/api/conversations", new { otherPlayerId = bobId });
        var conversationId = (await start.Content.ReadFromJsonAsync<ConversationIdResponse>())!.conversationId;
        var invite = await alice.PostAsJsonAsync($"/api/conversations/{conversationId}/invites", new { inviteeId = bobId });
        var inviteId = (await invite.Content.ReadFromJsonAsync<InviteIdResponse>())!.inviteId;
        var accept = await bob.PostAsync($"/api/invites/{inviteId}/accept", null);
        accept.StatusCode.Should().Be(HttpStatusCode.OK);
        TestLog.Pass("invite accepted");

        // 4. Poll for the session (async via RabbitMQ).
        TestLog.Step(4, 7, "poll for the GameSession");
        var session = await PollForSessionAsync(alice);
        session.Should().NotBeNull();
        var sessionId = session!.Id;
        TestLog.Pass($"session={sessionId}");

        // 5. Alice (inviter, moves first) ends turn.
        TestLog.Step(5, 7, "alice ends turn");
        var turn1 = await alice.PostAsJsonAsync($"/api/sessions/{sessionId}/turns", new { action = "EndTurn" });
        turn1.StatusCode.Should().Be(HttpStatusCode.OK);
        TestLog.Pass("alice's turn ended");

        // 6. Bob ends turn.
        TestLog.Step(6, 7, "bob ends turn");
        var turn2 = await bob.PostAsJsonAsync($"/api/sessions/{sessionId}/turns", new { action = "EndTurn" });
        turn2.StatusCode.Should().Be(HttpStatusCode.OK);
        TestLog.Pass("bob's turn ended");

        // 7. Alice finishes the game.
        TestLog.Step(7, 7, "alice finishes the game");
        var finish = await alice.PostAsJsonAsync($"/api/sessions/{sessionId}/turns", new { action = "Finish" });
        finish.StatusCode.Should().Be(HttpStatusCode.OK);
        TestLog.Pass("game finished");
    }

    private static async Task<GameSessionDto?> PollForSessionAsync(HttpClient player)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var response = await player.GetAsync("/api/sessions/mine");
            if (response.StatusCode == HttpStatusCode.OK)
            {
                var sessions = await response.Content.ReadFromJsonAsync<List<GameSessionDto>>();
                if (sessions is { Count: > 0 })
                {
                    return sessions[0];
                }
            }
            await Task.Delay(500);
        }
        return null;
    }

    private sealed record ConversationIdResponse(Guid conversationId);
    private sealed record InviteIdResponse(Guid inviteId);
    private sealed record GameSessionDto(Guid Id, string Status, Guid? CurrentTurnParticipantId, int CurrentStepNumber);
}
