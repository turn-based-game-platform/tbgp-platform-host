using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR.Client;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// A player an admin banned is told so on the hub and can no longer sign in; one who left can no longer sign in.
/// </summary>
[TestFixture]
public sealed class BanScenarioTests : ScenarioBase
{
    private const string ProbePath = "/api/players/me";
    private static readonly TimeSpan PushTimeout = TimeSpan.FromSeconds(30);

    [Test]
    public async Task AdminBan_ReachesThePlayersHub_AndBlocksTheirLogin()
    {
        TestLog.Scenario("ban");

        TestLog.Step(1, 4, "register a player and an admin; the player connects to the hub through the BFF");
        var playerEmail = $"player-{RunId}@test.com";
        await RegisterPlayerAsync(playerEmail, "player");
        var playerId = await PlayerIdAsync(playerEmail);
        using var admin = await LoginAdminAsync(await RegisterAdminAsync("admin"));
        using var player = await LoginAsync(playerEmail);

        var banned = new TaskCompletionSource<BanPush>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var hub = new HubConnectionBuilder()
            .WithUrl(new Uri($"{UserBff.BaseUrl}/hubs/notifications"), options => options.Cookies = player.Cookies)
            .Build();
        hub.On<BanPush>("OnUserBanned", push => banned.TrySetResult(push));
        await hub.StartAsync();

        TestLog.Step(2, 4, "the admin bans the player");
        await EnsureOkAsync(await admin.PostAsJsonAsync($"/api/admin/accounts/{playerId}/ban", new { reason = "Griefing" }));

        // The ban names the account, and the hub keeps each connection in the group of its token's account: one id, so
        // the push reaches the player it is about.
        TestLog.Step(3, 4, "the banned player's own hub connection is pushed the ban");
        var push = await banned.Task.WaitAsync(PushTimeout);
        push.PlayerId.Should().Be(playerId);
        push.Reason.Should().Be("Griefing");

        TestLog.Step(4, 4, "the banned player cannot sign in");
        (await CanSignInAsync(UserBff, playerEmail, ProbePath)).Should().BeFalse();
    }

    [Test]
    public async Task Deactivation_BlocksPlayerLogin()
    {
        TestLog.Scenario("deactivation");

        TestLog.Step(1, 2, "a player closes their account");
        var playerEmail = $"player-{RunId}@test.com";
        await RegisterPlayerAsync(playerEmail, "player");
        using (var player = await LoginAsync(playerEmail))
        {
            await EnsureOkAsync(await player.DeleteAsync("/api/accounts/me"));
        }

        TestLog.Step(2, 2, "they cannot sign in any more");
        (await CanSignInAsync(UserBff, playerEmail, ProbePath)).Should().BeFalse();
    }

    private sealed record BanPush(Guid PlayerId, string Reason);
}
