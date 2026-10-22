using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// E2E scenario: alice invites bob to a duel; bob accepts; a GameSession is created
/// in the Game Service (via RabbitMQ invite-accepted). Verifies the full cross-service
/// chain: BFF → Chat (invite) → RabbitMQ → Game (session).
/// </summary>
[TestFixture]
public sealed class InviteAcceptScenarioTests : ScenarioBase
{
    [Test]
    public async Task Invite_Accept_CreatesGameSession()
    {
        TestLog.Scenario("invite-accept");

        // 1. Register + confirm two players.
        TestLog.Step(1, 6, "register + confirm alice and bob");
        var aliceId = await RegisterPlayerAsync($"alice-{RunId}@test.com", "Alice");
        var bobId = await RegisterPlayerAsync($"bob-{RunId}@test.com", "Bob");
        TestLog.Pass($"alice={aliceId}, bob={bobId}");

        // 2. Log both in through the BFF.
        TestLog.Step(2, 6, "login alice and bob through BFF");
        using var alice = await LoginAsync($"alice-{RunId}@test.com");
        using var bob = await LoginAsync($"bob-{RunId}@test.com");
        TestLog.Pass("both logged in");

        // 3. Alice starts a conversation with Bob.
        TestLog.Step(3, 6, "alice starts a conversation with bob");
        var start = await alice.PostAsJsonAsync("/api/conversations", new { otherPlayerId = bobId });
        start.StatusCode.Should().Be(HttpStatusCode.OK);
        var conversationId = (await start.Content.ReadFromJsonAsync<ConversationIdResponse>())!.conversationId;
        TestLog.Pass($"conversation={conversationId}");

        // 4. Alice sends an invite to Bob.
        TestLog.Step(4, 6, "alice sends an invite to bob");
        var invite = await alice.PostAsJsonAsync(
            $"/api/conversations/{conversationId}/invites", new { inviteeId = bobId });
        invite.StatusCode.Should().Be(HttpStatusCode.OK);
        var inviteId = (await invite.Content.ReadFromJsonAsync<InviteIdResponse>())!.inviteId;
        TestLog.Pass($"invite={inviteId}");

        // 5. Bob accepts the invite.
        TestLog.Step(5, 6, "bob accepts the invite");
        var accept = await bob.PostAsync($"/api/invites/{inviteId}/accept", null);
        accept.StatusCode.Should().Be(HttpStatusCode.OK);
        TestLog.Pass("invite accepted");

        // 6. Poll Bob's sessions until the GameSession appears (async via RabbitMQ).
        TestLog.Step(6, 6, "poll bob's sessions for the new GameSession");
        var session = await PollForSessionAsync(bob, bobId);
        session.Should().NotBeNull("the accepted invite should create a GameSession via RabbitMQ");
        TestLog.Pass($"session={session!.Id}");
    }

    private static async Task<GameSessionDto?> PollForSessionAsync(HttpClient bob, Guid bobId)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var response = await bob.GetAsync("/api/sessions/mine");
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
