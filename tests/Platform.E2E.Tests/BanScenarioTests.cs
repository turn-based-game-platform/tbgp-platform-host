using System.Net.Http.Json;
using FluentAssertions;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>A player an admin banned, or one who left, can no longer sign in.</summary>
[TestFixture]
public sealed class BanScenarioTests : ScenarioBase
{
    private const string ProbePath = "/api/players/me";

    [Test]
    public async Task AdminBan_BlocksPlayerLogin()
    {
        TestLog.Scenario("ban");

        TestLog.Step(1, 3, "register a player and an admin");
        var playerEmail = $"player-{RunId}@test.com";
        await RegisterPlayerAsync(playerEmail, "player");
        var playerId = await ProfileIdAsync(playerEmail);
        using var admin = await LoginAdminAsync(await RegisterAdminAsync("admin"));

        TestLog.Step(2, 3, "the admin bans the player");
        await EnsureOkAsync(await admin.PostAsJsonAsync($"/api/admin/players/{playerId}/ban", new { reason = "Griefing" }));

        TestLog.Step(3, 3, "the banned player cannot sign in");
        (await CanSignInAsync(UserBff, playerEmail, ProbePath)).Should().BeFalse();
    }

    [Test]
    public async Task Deactivation_BlocksPlayerLogin()
    {
        TestLog.Scenario("deactivation");

        TestLog.Step(1, 2, "a player deactivates their account");
        var playerEmail = $"player-{RunId}@test.com";
        await RegisterPlayerAsync(playerEmail, "player");
        using (var player = await LoginAsync(playerEmail))
        {
            await EnsureOkAsync(await player.DeleteAsync(ProbePath));
        }

        TestLog.Step(2, 2, "they cannot sign in any more");
        (await CanSignInAsync(UserBff, playerEmail, ProbePath)).Should().BeFalse();
    }
}
