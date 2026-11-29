using System.Net;
using FluentAssertions;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// Signing out of an app ends the sign-in at the Identity Service too: in the same browser, the next sign-in asks for the
/// password again — on a shared computer, the next person does not walk in as the last.
/// </summary>
[TestFixture]
public sealed class SignOutScenarioTests : ScenarioBase
{
    [TestCase("user")]
    [TestCase("admin")]
    public async Task SigningOut_EndsTheSignInAtTheIdentityService(string app)
    {
        TestLog.Scenario($"sign-out: the {app} app");
        var playerApp = app == "user";
        var email = playerApp ? $"player-{RunId}@test.com" : await RegisterAdminAsync("admin");
        if (playerApp)
        {
            await RegisterPlayerAsync(email, "player");
        }

        using var browser = playerApp ? await LoginAsync(email) : await LoginAdminAsync(email);
        var probePath = playerApp ? "/api/players/me" : "/api/admin/accounts?pageSize=1";

        TestLog.Step(1, 4, "signed in, the browser goes through a new sign-in without the password: the Identity Service's own is alive");
        Auth.SignsInWithoutAsking(await Auth.AuthorizeAsync(browser)).Should().BeTrue();

        TestLog.Step(2, 4, "signing out leads through the Identity Service's end of its sign-in back to the app");
        (await Auth.SignOutAsync(browser)).Should().Be(Auth.AppRoot);

        TestLog.Step(3, 4, "the app's session is gone");
        (await browser.GetAsync(probePath)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        TestLog.Step(4, 4, "a new sign-in in the same browser asks for the password");
        Auth.AsksForThePassword(await Auth.AuthorizeAsync(browser)).Should().BeTrue();
    }
}
