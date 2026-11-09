using FluentAssertions;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>The seeded owner makes and unmakes an admin through the admin app; the right follows at the next sign-in.</summary>
[TestFixture]
public sealed class OwnerAndAdminsScenarioTests : ScenarioBase
{
    private const string AdminProbePath = "/api/admin/players?pageSize=1";
    private const string PlayerProbePath = "/api/players/me";

    [Test]
    public async Task TheOwner_MakesAnAdmin_AndTakesTheRightBack()
    {
        TestLog.Scenario("owner-and-admins");

        TestLog.Step(1, 4, "a player cannot sign in to the admin app");
        var email = $"player-{RunId}@test.com";
        await RegisterPlayerAsync(email, "player");
        var profileId = await ProfileIdAsync(email);
        (await CanSignInAsync(AdminBff, email, AdminProbePath)).Should().BeFalse();

        TestLog.Step(2, 4, "the owner makes them an admin");
        using var owner = await LoginOwnerAsync();
        await EnsureOkAsync(await owner.PostAsync($"/api/admin/players/{profileId}/grant-admin", null));

        TestLog.Step(3, 4, "now they can");
        (await CanSignInAsync(AdminBff, email, AdminProbePath)).Should().BeTrue();

        TestLog.Step(4, 4, "the owner takes it back: no admin app, the player app stays");
        await EnsureOkAsync(await owner.PostAsync($"/api/admin/players/{profileId}/revoke-admin", null));
        (await CanSignInAsync(AdminBff, email, AdminProbePath)).Should().BeFalse();
        (await CanSignInAsync(UserBff, email, PlayerProbePath)).Should().BeTrue();
    }
}
