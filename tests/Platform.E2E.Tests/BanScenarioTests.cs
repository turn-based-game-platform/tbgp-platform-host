using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR.Client;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// An account whose access is taken away loses it at once: a banned player is told so on the hub, then the hub connection
/// closes, the session ends and the player can no longer sign in; a player who closes their account the same.
/// </summary>
[TestFixture]
public sealed class BanScenarioTests : ScenarioBase
{
    private const string ProbePath = "/api/players/me";
    private static readonly TimeSpan PushTimeout = TimeSpan.FromSeconds(30);

    [Test]
    public async Task AdminBan_ReachesThePlayersHub_EndsTheirSession_AndBlocksTheirLogin()
    {
        TestLog.Scenario("ban");

        TestLog.Step(1, 5, "register a player and an admin; the player connects to the hub through the BFF");
        var playerEmail = $"player-{RunId}@test.com";
        await RegisterPlayerAsync(playerEmail, "player");
        var playerId = await PlayerIdAsync(playerEmail);
        using var admin = await LoginAdminAsync(await RegisterAdminAsync("admin"));
        using var player = await LoginAsync(playerEmail);

        var banned = new TaskCompletionSource<BanPush>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var hub = NotificationHub.Of(UserBff, player);
        hub.Connection.On<BanPush>("OnUserBanned", push => banned.TrySetResult(push));
        await hub.Connection.StartAsync();

        TestLog.Step(2, 5, "the admin bans the player");
        await EnsureOkAsync(await admin.PostAsJsonAsync($"/api/admin/accounts/{playerId}/ban", new { reason = "Griefing" }));

        // The ban names the account, and the hub keeps each connection by its token's account: one id, so the push
        // reaches the player it is about. Nothing reaches a closed connection, so a push that arrived came before the
        // closing — the player is told why.
        TestLog.Step(3, 5, "the banned player's own hub connection is pushed the ban, then closed");
        var push = await banned.Task.WaitAsync(PushTimeout);
        push.PlayerId.Should().Be(playerId);
        push.Reason.Should().Be("Griefing");
        await hub.Closed.WaitAsync(PushTimeout);

        TestLog.Step(4, 5, "the player's session has ended: the next call is a 401, not only the next token refresh");
        await SessionEndedAsync(player, ProbePath);

        TestLog.Step(5, 5, "the banned player cannot sign in");
        (await CanSignInAsync(UserBff, playerEmail, ProbePath)).Should().BeFalse();
    }

    [Test]
    public async Task Deactivation_EndsThePlayersSessionAndHub_AndBlocksTheirLogin()
    {
        TestLog.Scenario("deactivation");

        TestLog.Step(1, 3, "a player connected to the hub closes their account");
        var playerEmail = $"player-{RunId}@test.com";
        await RegisterPlayerAsync(playerEmail, "player");
        using var player = await LoginAsync(playerEmail);
        await using var hub = NotificationHub.Of(UserBff, player);
        await hub.Connection.StartAsync();
        await EnsureOkAsync(await player.DeleteAsync("/api/accounts/me"));

        TestLog.Step(2, 3, "the hub connection closes and the session ends");
        await hub.Closed.WaitAsync(PushTimeout);
        await SessionEndedAsync(player, ProbePath);

        TestLog.Step(3, 3, "they cannot sign in any more");
        (await CanSignInAsync(UserBff, playerEmail, ProbePath)).Should().BeFalse();
    }

    private sealed record BanPush(Guid PlayerId, string Reason);
}
