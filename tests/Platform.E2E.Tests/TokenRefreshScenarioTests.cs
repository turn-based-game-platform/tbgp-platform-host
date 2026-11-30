using FluentAssertions;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// A session outlives its access token: the BFF renews the token from its refresh token before a call, and the player
/// never signs in again.
/// </summary>
[TestFixture]
public sealed class TokenRefreshScenarioTests : ScenarioBase
{
    // Past the token's expiry by more than the clocks of one machine can differ: the token the player signed in with is
    // dead for certain when the wait ends.
    private static readonly TimeSpan PastTheExpiry = TimeSpan.FromSeconds(5);

    [Test]
    public async Task AnExpiredAccessToken_IsRenewedWithoutANewSignIn()
    {
        TestLog.Scenario("silent refresh");

        TestLog.Step(1, 2, "a player signs in, then outlives the access token the sign-in gave");
        var email = $"player-{RunId}@test.com";
        var playerId = await RegisterPlayerAsync(email, "player");
        using var player = await LoginAsync(email);
        // The expiry itself is what is tested: nothing happens while the clock runs, so there is nothing to watch. The
        // Identity Service, which answers the call below, refuses an expired token at once — it allows no clock skew.
        await Task.Delay(TestConfig.AccessTokenLifetime + PastTheExpiry);

        TestLog.Step(2, 2, "the next call through the BFF is served: the BFF renewed the token on the way");
        (await ReadOkAsync<Profile>(await player.GetAsync("/api/players/me"))).Id.Should().Be(playerId);
    }

    private sealed record Profile(Guid Id);
}
