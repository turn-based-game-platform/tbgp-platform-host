using FluentAssertions;
using Microsoft.AspNetCore.SignalR.Client;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// The seeded owner makes and unmakes an admin through the admin app: the right follows at the next sign-in, and taking
/// it back ends the admin app's session and admin connection at once, the player app's left as they are.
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

        TestLog.Step(1, 5, "a player cannot sign in to the admin app");
        var email = $"player-{RunId}@test.com";
        await RegisterPlayerAsync(email, "player");
        var playerId = await PlayerIdAsync(email);
        (await CanSignInAsync(AdminBff, email, AdminProbePath)).Should().BeFalse();

        TestLog.Step(2, 5, "the owner makes them an admin");
        using var owner = await LoginOwnerAsync();
        await EnsureOkAsync(await owner.PostAsync($"/api/admin/accounts/{playerId}/grant-admin", null));

        TestLog.Step(3, 5, "now they can: signed in to both apps, each connected to the hub");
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
        TestLog.Step(5, 5, "the player app stays: its session and connection live, and the admin app refuses a new sign-in");
        playerHub.Connection.State.Should().Be(HubConnectionState.Connected);
        await EnsureOkAsync(await playerApp.GetAsync(PlayerProbePath));
        (await CanSignInAsync(AdminBff, email, AdminProbePath)).Should().BeFalse();
        (await CanSignInAsync(UserBff, email, PlayerProbePath)).Should().BeTrue();
    }
}
