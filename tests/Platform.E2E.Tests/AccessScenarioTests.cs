using System.Net;
using FluentAssertions;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>Who reaches what through the real BFFs and services.</summary>
[TestFixture]
public sealed class AccessScenarioTests : ScenarioBase
{
    [TestCase("user")]
    [TestCase("admin")]
    public async Task AnAnonymousCaller_IsStoppedByTheBff(string app)
    {
        TestLog.Scenario($"access: anonymous, {app} app");
        var (baseUrl, path) = app == "user"
            ? (UserBff.BaseUrl, "/api/players/me")
            : (AdminBff.BaseUrl, "/api/admin/accounts");

        using var client = new HttpClient(TestHttp.Handler()) { BaseAddress = new Uri(baseUrl + "/") };
        client.DefaultRequestHeaders.Add("X-CSRF", "1");

        (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async Task APlayerOutsideAConversation_DoesNotFindIt()
    {
        TestLog.Scenario("access: not a participant");

        var aliceEmail = $"alice-{RunId}@test.com";
        var carolEmail = $"carol-{RunId}@test.com";
        await RegisterPlayerAsync(aliceEmail, "alice");
        var bobId = await RegisterPlayerAsync($"bob-{RunId}@test.com", "bob");
        await RegisterPlayerAsync(carolEmail, "carol");
        using var alice = await LoginAsync(aliceEmail);
        using var carol = await LoginAsync(carolEmail);

        var conversationId = await StartConversationAsync(alice, bobId);

        (await carol.GetAsync($"/api/conversations/{conversationId}/messages")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task APlayerSigningInToTheAdminApp_IsSentToTheAppNamingWhy()
    {
        TestLog.Scenario("access: a player signs in to the admin app");

        var email = $"player-{RunId}@test.com";
        await AddPasskeyAsync(email, await RegisterPlayerAsync(email, "player"));

        // The Identity Service refuses the admin scope to an account without admin rights, whatever it signs in with.
        await ShouldBeDeniedAsync(() => LoginAdminAsync(email));
    }

    [Test]
    public async Task AnAdminSigningInToTheAdminAppWithThePassword_IsSentToTheAppNamingWhy()
    {
        TestLog.Scenario("access: an admin signs in to the admin app with the password");

        var email = await RegisterAdminAsync("admin");

        // The admin app's sign-in page offers the key alone; the password posted to it all the same signs in at the Identity
        // Service, which grants the admin scope to a sign-in with a passkey only.
        await ShouldBeDeniedAsync(() => LoginAdminWithThePasswordAsync(email));
    }

    [Test]
    public async Task AnAdminInThePlayerApp_HasNoAdminRoutes()
    {
        TestLog.Scenario("access: admin through the player app");

        using var admin = await LoginAsync(await RegisterAdminAsync("admin"));

        (await admin.GetAsync("/api/admin/accounts")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
