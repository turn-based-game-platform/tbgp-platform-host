using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// E2E scenario: two players start a conversation and exchange messages, entirely
/// through the User BFF. Verifies the full path BFF → Chat Service → PostgreSQL.
/// </summary>
[TestFixture]
public sealed class ChatDialogScenarioTests : ScenarioBase
{
    [Test]
    public async Task TwoPlayers_CanStartConversation_AndExchangeMessages()
    {
        TestLog.Scenario("chat-dialog");

        // 1. Register + confirm two players.
        TestLog.Step(1, 5, "register + confirm alice and bob");
        var aliceId = await RegisterPlayerAsync($"alice-{RunId}@test.com", "Alice");
        var bobId = await RegisterPlayerAsync($"bob-{RunId}@test.com", "Bob");
        TestLog.Pass($"alice={aliceId}, bob={bobId}");

        // 2. Log both in through the BFF.
        TestLog.Step(2, 5, "login alice and bob through BFF");
        using var alice = await LoginAsync($"alice-{RunId}@test.com");
        using var bob = await LoginAsync($"bob-{RunId}@test.com");
        TestLog.Pass("both logged in (session cookies set)");

        // 3. Alice starts a conversation with Bob (get-or-create).
        TestLog.Step(3, 5, "alice starts a conversation with bob");
        var start = await alice.PostAsJsonAsync("/api/conversations", new { otherPlayerId = bobId });
        start.StatusCode.Should().Be(HttpStatusCode.OK);
        var startBody = await start.Content.ReadFromJsonAsync<ConversationIdResponse>();
        var conversationId = startBody!.conversationId;
        TestLog.Pass($"conversation={conversationId}");

        // 4. Alice sends a message.
        TestLog.Step(4, 5, "alice sends a message");
        var send = await alice.PostAsJsonAsync(
            $"/api/conversations/{conversationId}/messages", new { body = "Hello Bob!" });
        send.StatusCode.Should().Be(HttpStatusCode.OK);
        TestLog.Pass("message sent");

        // 5. Bob reads the message history.
        TestLog.Step(5, 5, "bob reads message history");
        var history = await bob.GetAsync($"/api/conversations/{conversationId}/messages?page=1&pageSize=10");
        history.StatusCode.Should().Be(HttpStatusCode.OK);
        var page = await history.Content.ReadFromJsonAsync<PageResult<MessageDto>>();
        page!.Items.Should().ContainSingle(m => m.Body == "Hello Bob!");
        TestLog.Pass("bob sees alice's message");
    }

    private sealed record ConversationIdResponse(Guid conversationId);
    private sealed record PageResult<T>(List<T> Items, int Page, int PageSize, long TotalItems);
    private sealed record MessageDto(Guid Id, Guid ConversationId, Guid? SenderId, string Body, DateTime SentAtUtc);
}
