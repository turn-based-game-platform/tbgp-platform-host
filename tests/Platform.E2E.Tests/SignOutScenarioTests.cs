using System.Net;
using FluentAssertions;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// Signing out of an app ends the sign-in at the Identity Service too: in the same browser, the next sign-in is asked for
/// again — on a shared computer, the next person does not walk in as the last.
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

        TestLog.Step(1, 4, "signed in, the browser holds the Identity Service's own sign-in: the player app goes through a new "
            + "sign-in without asking, the admin app asks for one made anew all the same");
        (await Auth.SignedInAtTheIdentityServiceAsync(browser, Identity)).Should().BeTrue();
        var next = await Auth.AuthorizeAsync(browser);
        (playerApp ? Auth.SignsInWithoutAsking(next) : Auth.AsksToSignIn(next)).Should().BeTrue();

        TestLog.Step(2, 4, "signing out leads through the Identity Service's end of its sign-in back to the app");
        (await Auth.SignOutAsync(browser)).Should().Be(Auth.AppRoot);

        TestLog.Step(3, 4, "the app's session is gone");
        (await browser.GetAsync(probePath)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        TestLog.Step(4, 4, "the Identity Service's own sign-in is gone too, and a new sign-in in the same browser is asked for");
        (await Auth.SignedInAtTheIdentityServiceAsync(browser, Identity)).Should().BeFalse();
        Auth.AsksToSignIn(await Auth.AuthorizeAsync(browser)).Should().BeTrue();
    }
}
