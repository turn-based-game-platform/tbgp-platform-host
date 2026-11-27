using FluentAssertions;
using NUnit.Framework;
using TurnBasedGame.IdentityService.Api.Endpoints;
using AdminBffProxy = TurnBasedGame.AdminBffService.Api.Proxy.ProxyConfig;
using UserBffProxy = TurnBasedGame.UserBffService.Api.Proxy.ProxyConfig;

namespace TurnBasedGame.Platform.Consistency.Tests;

/// <summary>
/// A BFF lets through the body its service takes: a proxied route past the platform's default carries the very limit
/// the service declares for it. Each repository names the value itself — a BFF references no service — so this holds
/// the copies equal; each side's own tests check that its route declares its value. No stack is needed.
/// </summary>
[TestFixture]
public sealed class BodyLimitSyncTests
{
    [Test]
    public void TheUserBff_ShouldTakeTheAvatarTheIdentityServiceTakes() =>
        UserBffProxy.AvatarUploadBytes.Should().Be(IdentityEndpoints.AvatarUploadBytes);

    [Test]
    public void TheAdminBff_ShouldTakeTheTemplateTheIdentityServiceTakes() =>
        AdminBffProxy.EmailTemplateBodyBytes.Should().Be(EmailTemplateEndpoints.TemplateBodyBytes);
}
