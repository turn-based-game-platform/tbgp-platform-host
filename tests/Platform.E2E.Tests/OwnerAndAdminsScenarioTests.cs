using FluentAssertions;
using Microsoft.AspNetCore.SignalR.Client;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// The seeded owner makes and unmakes an admin through the admin app: the player's own passkey opens the admin app from
/// the next sign-in, and taking the right back ends the admin app's session and admin connection at once, the player
/// app's left as they are.
/// </summary>
[TestFixture]
public sealed class OwnerAndAdminsScenarioTests : ScenarioBase
{
    private const string AdminProbePath = "/api/admin/accounts?pageSize=1";
    private const string PlayerProbePath = "/api/players/me";
    private static readonly TimeSpan HubTimeout = TimeSpan.FromSeconds(30);

    [Test]
    public async Task TheOwner_MakesAnAdmin_AndTakesTheRightBack()
    {
        TestLog.Scenario("owner-and-admins");

        TestLog.Step(1, 5, "a player with a passkey cannot sign in to the admin app");
        var email = $"player-{RunId}@test.com";
        var playerId = await RegisterPlayerAsync(email, "player");
        await AddPasskeyAsync(email, playerId);
        await ShouldBeDeniedAsync(() => LoginAdminAsync(email));

        TestLog.Step(2, 5, "the owner makes them an admin");
        using var owner = await LoginOwnerAsync();
        await EnsureOkAsync(await owner.PostAsync($"/api/admin/accounts/{playerId}/grant-admin", null));

        TestLog.Step(3, 5, "now the same key can: signed in to both apps, each connected to the hub");
        using var adminApp = await LoginAdminAsync(email);
        await EnsureOkAsync(await adminApp.GetAsync(AdminProbePath));
        using var playerApp = await LoginAsync(email);
        await using var adminHub = NotificationHub.Of(AdminBff, adminApp);
        await using var playerHub = NotificationHub.Of(UserBff, playerApp);
        await adminHub.Connection.StartAsync();
        await playerHub.Connection.StartAsync();

        TestLog.Step(4, 5, "the owner takes it back: the admin app's session and connection end at once");
        await EnsureOkAsync(await owner.PostAsync($"/api/admin/accounts/{playerId}/revoke-admin", null));
        await adminHub.Closed.WaitAsync(HubTimeout);
        await SessionEndedAsync(adminApp, AdminProbePath);

        // The hub closed the admin connection while handling the event, so by now it would have closed this one too.
        TestLog.Step(5, 5, "the player app stays: its session and connection live, and the admin app refuses the key again");
        playerHub.Connection.State.Should().Be(HubConnectionState.Connected);
        await EnsureOkAsync(await playerApp.GetAsync(PlayerProbePath));
        await ShouldBeDeniedAsync(() => LoginAdminAsync(email));
        (await CanSignInAsync(email, PlayerProbePath)).Should().BeTrue();
    }
}
