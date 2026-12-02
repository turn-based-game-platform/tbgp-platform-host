using FluentAssertions;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// What an account signs in with changes on the Identity Service's own pages — the password changed or reset by an emailed
/// link, the e-mail address changed and taken back, a passkey removed — and the account's sessions end at once in both
/// apps, its hub connections with them: the Identity Service's event reaches both BFFs and the hub.
/// </summary>
[TestFixture]
public sealed class AccountCredentialsScenarioTests : ScenarioBase
{
    private const string PlayerProbePath = "/api/players/me";
    private const string AdminProbePath = "/api/admin/accounts?pageSize=1";
    private static readonly TimeSpan HubTimeout = TimeSpan.FromSeconds(30);

    [Test]
    public async Task ChangingThePassword_EndsTheSessionsOfBothApps_AndTheHubConnection()
    {
        TestLog.Scenario("password change");

        TestLog.Step(1, 4, "an admin signed in to both apps, the player app connected to the hub");
        var email = await RegisterAdminAsync("admin");
        using var adminApp = await LoginAdminAsync(email);
        using var playerApp = await LoginAsync(email);
        await using var hub = NotificationHub.Of(UserBff, playerApp);
        await hub.Connection.StartAsync();

        TestLog.Step(2, 4, "the password is changed on the Identity Service's page");
        using (var browser = await SignInHereAsync(email))
        {
            await AccountPages.ChangePasswordAsync(browser, Password, NewPassword);
        }

        TestLog.Step(3, 4, "both apps' sessions end at once, and the hub connection closes");
        await hub.Closed.WaitAsync(HubTimeout);
        await SessionEndedAsync(playerApp, PlayerProbePath);
        await SessionEndedAsync(adminApp, AdminProbePath);

        TestLog.Step(4, 4, "the previous password no longer signs in, the new one does");
        (await CanSignInAsync(email, PlayerProbePath)).Should().BeFalse();
        (await CanSignInAsync(email, PlayerProbePath, NewPassword)).Should().BeTrue();
    }

    [Test]
    public async Task AForgottenPassword_IsResetByTheEmailedLink_EndingTheSessionAndTheHubConnection()
    {
        TestLog.Scenario("password reset");

        TestLog.Step(1, 3, "a player signed in to the player app, connected to the hub");
        var email = $"player-{RunId}@test.com";
        await RegisterPlayerAsync(email, "player");
        using var playerApp = await LoginAsync(email);
        await using var hub = NotificationHub.Of(UserBff, playerApp);
        await hub.Connection.StartAsync();

        TestLog.Step(2, 3, "elsewhere, the password is reset by the link \"Forgot your password?\" emails: the session ends at once, "
            + "and the hub connection closes");
        await AccountPages.ResetPasswordAsync(Identity, email, NewPassword);
        await hub.Closed.WaitAsync(HubTimeout);
        await SessionEndedAsync(playerApp, PlayerProbePath);

        TestLog.Step(3, 3, "the previous password no longer signs in, the new one does");
        (await CanSignInAsync(email, PlayerProbePath)).Should().BeFalse();
        (await CanSignInAsync(email, PlayerProbePath, NewPassword)).Should().BeTrue();
    }

    [Test]
    public async Task AnEmailChange_IsConfirmedFromTheNewAddress_AndTakenBackFromThePreviousOne()
    {
        TestLog.Scenario("e-mail change and its way back");

        TestLog.Step(1, 4, "a player signed in to the player app");
        var email = $"player-{RunId}@test.com";
        var newEmail = $"player-moved-{RunId}@test.com";
        await RegisterPlayerAsync(email, "player");
        using var playerApp = await LoginAsync(email);

        TestLog.Step(2, 4, "the address is changed on the Identity Service's page and confirmed by the link sent to the new one: "
            + "the session ends at once");
        using (var browser = await SignInHereAsync(email))
        {
            await AccountPages.ChangeEmailAsync(browser, Password, newEmail);
        }

        await SessionEndedAsync(playerApp, PlayerProbePath);

        TestLog.Step(3, 4, "the new address signs in, the previous one no longer");
        using var movedApp = await LoginAsync(newEmail);
        (await CanSignInAsync(email, PlayerProbePath)).Should().BeFalse();

        TestLog.Step(4, 4, "the notice to the previous address takes it back with a new password: the session ends again, and "
            + "only the previous address signs in");
        await AccountPages.TakeEmailBackAsync(email, NewPassword);
        await SessionEndedAsync(movedApp, PlayerProbePath);
        (await CanSignInAsync(email, PlayerProbePath, NewPassword)).Should().BeTrue();
        (await CanSignInAsync(newEmail, PlayerProbePath, NewPassword)).Should().BeFalse();
    }

    [Test]
    public async Task RemovingAPasskey_ByTheEmailedLink_EndsTheAccountsSessions()
    {
        TestLog.Scenario("passkey removal");

        TestLog.Step(1, 3, "a player with a passkey, signed in to the player app");
        var email = $"player-{RunId}@test.com";
        var device = await AddPasskeyAsync(email, await RegisterPlayerAsync(email, "player"));
        using var playerApp = await LoginAsync(email);

        // The Identity Service sends one passkey email a minute per account: the request is asked again until it goes out.
        TestLog.Step(2, 3, "the key is removed by the emailed link, on the Identity Service's security page: the session ends at once");
        using var browser = await SignInHereAsync(email);
        await AccountPages.RemovePasskeyAsync(browser, email, device);
        await SessionEndedAsync(playerApp, PlayerProbePath);

        TestLog.Step(3, 3, "the security page no longer names the key, and the browser that removed it stays signed in there");
        (await AccountPages.HoldsPasskeyAsync(browser, device)).Should().BeFalse();
    }
}
