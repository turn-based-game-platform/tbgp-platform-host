using System.Diagnostics;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR.Client;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// The realtime path through the BFF's hub route, and one trace from a player's request across the broker into the
/// services that consume it — the game service and the notification service, which pushes — read from the logs the stack
/// ships to Seq.
/// </summary>
[TestFixture]
public sealed class RealtimeAndTraceScenarioTests : ScenarioBase
{
    private static readonly TimeSpan PushTimeout = TimeSpan.FromSeconds(30);

    [Test]
    public async Task Pushes_ReachTheHub_AndOneTrace_CrossesTheBroker()
    {
        TestLog.Scenario("realtime-and-trace");

        TestLog.Step(1, 4, "bob connects to the hub through the BFF");
        var aliceEmail = $"alice-{RunId}@test.com";
        var bobEmail = $"bob-{RunId}@test.com";
        await RegisterPlayerAsync(aliceEmail, "alice");
        var bobId = await RegisterPlayerAsync(bobEmail, "bob");
        using var alice = await LoginAsync(aliceEmail);
        using var bob = await LoginAsync(bobEmail);

        var messageReceived = new TaskCompletionSource<MessagePush>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sessionStarted = new TaskCompletionSource<SessionPush>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var hub = NotificationHub.Of(UserBff, bob);
        hub.Connection.On<MessagePush>("OnMessageReceived", push => messageReceived.TrySetResult(push));
        hub.Connection.On<SessionPush>("OnSessionStarted", push => sessionStarted.TrySetResult(push));
        await hub.Connection.StartAsync();

        TestLog.Step(2, 4, "alice writes, and bob is pushed the message");
        var conversationId = await StartConversationAsync(alice, bobId);
        await EnsureOkAsync(await alice.PostAsJsonAsync($"/api/conversations/{conversationId}/messages", new { body = "ping" }));
        (await messageReceived.Task.WaitAsync(PushTimeout)).BodyPreview.Should().Be("ping");

        TestLog.Step(3, 4, "bob accepts an invite under a trace of the test's own, and is pushed the game");
        var inviteId = await InviteAsync(alice, conversationId, bobId);
        var traceId = ActivityTraceId.CreateRandom().ToHexString();
        using var accept = new HttpRequestMessage(HttpMethod.Post, $"/api/invites/{inviteId}/accept");
        accept.Headers.Add("traceparent", $"00-{traceId}-{ActivitySpanId.CreateRandom().ToHexString()}-01");
        await EnsureOkAsync(await bob.SendAsync(accept));
        var session = await sessionStarted.Task.WaitAsync(PushTimeout);

        TestLog.Step(4, 4, "that trace holds the chat service's line, the game service's and the notification service's");
        using var seq = new HttpClient(TestHttp.Handler()) { BaseAddress = new Uri(TestConfig.SeqBaseUrl + "/") };
        var filter = Uri.EscapeDataString($"@TraceId = '{traceId}'");
        await EventuallyAsync(
            async () =>
            {
                var events = await seq.GetStringAsync($"api/events?filter={filter}&count=200&render=true");
                return events.Contains(inviteId.ToString(), StringComparison.Ordinal)
                    && events.Contains(session.GameSessionId.ToString(), StringComparison.Ordinal)
                    ? events
                    : null;
            },
            "the trace's lines from the chat and the game services in Seq");

        // The notification service writes no line of its own: the platform's line of each consumed message is its step —
        // here the game's start, which it pushed to bob.
        var notificationsStep = Uri.EscapeDataString(
            $"@TraceId = '{traceId}' and Application = '{NotificationService}' and SourceContext = '{ConsumeLog}' " +
            $"and MessageType = '{GameStartedEvent}'");
        await EventuallyAsync(
            async () =>
            {
                var events = await seq.GetStringAsync($"api/events?filter={notificationsStep}&count=1");
                return events.Contains(ConsumeLog, StringComparison.Ordinal) ? events : null;
            },
            "the notification service's line of the game's start under the trace in Seq");
    }

    // The process, the category of the platform's line of a consumed message and the game's start's type, as the logs
    // name them (the suite references no service and no contracts).
    private const string NotificationService = "TurnBasedGame.NotificationService.Api";
    private const string ConsumeLog = "Platform.Shared.Messaging.ConsumeLog";
    private const string GameStartedEvent = "GameSessionStartedEvent";

    private sealed record MessagePush(string BodyPreview);

    private sealed record SessionPush(Guid GameSessionId);
}
