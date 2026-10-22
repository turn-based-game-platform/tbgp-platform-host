using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// E2E scenario: an admin bans a player; the banned player can no longer log in.
/// Verifies the full path Admin BFF → Identity (ban) → login gate.
/// </summary>
[TestFixture]
public sealed class BanScenarioTests : ScenarioBase
{
    [Test]
    public async Task AdminBan_BlocksPlayerLogin()
    {
        TestLog.Scenario("ban");

        // 1. Register + confirm a player and an admin.
        TestLog.Step(1, 5, "register + confirm player and admin");
        var playerUserId = await RegisterPlayerAsync($"player-{RunId}@test.com", "Player");
        var adminId = await RegisterPlayerAsync($"admin-{RunId}@test.com", "Admin");
        // The ban route's {id} is PlayerProfile.Id, not the Identity UserId returned
        // by /register — these are distinct GUIDs (see Db.GetPlayerProfileIdAsync).
        var playerId = await Db.GetPlayerProfileIdAsync(TestConfig.IdentityConnectionString, playerUserId);
        TestLog.Pass($"player={playerId} (userId={playerUserId}), admin={adminId}");

        // 2. Grant the Admin role to the admin (fixture setup).
        TestLog.Step(2, 5, "grant Admin role to admin");
        await Db.SeedAdminRoleAsync(TestConfig.IdentityConnectionString, adminId);
        TestLog.Pass("admin role granted");

        // 3. Admin logs in through the Admin BFF.
        TestLog.Step(3, 5, "admin logs in through Admin BFF");
        using var admin = await LoginAdminAsync($"admin-{RunId}@test.com");
        TestLog.Pass("admin logged in");

        // 4. Admin bans the player.
        TestLog.Step(4, 5, "admin bans the player");
        var ban = await admin.PostAsJsonAsync(
            $"/api/admin/players/{playerId}/ban", new { reason = "Griefing" });
        ban.StatusCode.Should().Be(HttpStatusCode.OK);
        TestLog.Pass("player banned");

        // 5. The banned player cannot log in (login redirects with error=invalid).
        TestLog.Step(5, 5, "banned player attempts login");
        var loginAttempt = await TryLoginAsync($"player-{RunId}@test.com");
        loginAttempt.Should().BeFalse("a banned player must not be able to log in");
        TestLog.Pass("banned player rejected");
    }

    /// <summary>Attempts a full BFF login; returns true if it succeeds.</summary>
    private async Task<bool> TryLoginAsync(string email)
    {
        try
        {
            using var client = await LoginAsync(email);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}
