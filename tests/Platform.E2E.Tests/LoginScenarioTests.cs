using System.Net;
using FluentAssertions;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// E2E scenario (minimal): the BFF login endpoint starts the Authorization Code flow
/// by redirecting to the Identity Service authorize endpoint. This verifies the login
/// entry point works without driving the full PKCE flow (which is covered by the
/// other scenarios and identity's own tests).
/// </summary>
[TestFixture]
public sealed class LoginScenarioTests : ScenarioBase
{
    [Test]
    public async Task BffLogin_RedirectsToAuthorize()
    {
        TestLog.Scenario("login-entry");

        TestLog.Step(1, 1, "GET /login on the User BFF");
        var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = true };
        using var client = new HttpClient(handler) { BaseAddress = new Uri(UserBff.BaseUrl + "/") };

        var response = await client.GetAsync("/login");

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location.Should().NotBeNull();
        response.Headers.Location!.ToString().Should().Contain("/connect/authorize");
        TestLog.Pass($"redirected to {response.Headers.Location}");
    }
}
