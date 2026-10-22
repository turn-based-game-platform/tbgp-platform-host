using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// Base class for scenario fixtures. Provides the HTTP clients and a unique run id so
/// tests are idempotent across repeated runs against a persistent stack.
/// </summary>
public abstract class ScenarioBase
{
    protected ApiClient Identity { get; private set; } = null!;
    protected ApiClient UserBff { get; private set; } = null!;
    protected ApiClient AdminBff { get; private set; } = null!;

    /// <summary>Unique per-test suffix for emails/names (idempotency).</summary>
    protected string RunId { get; private set; } = null!;

    [SetUp]
    public void SetUp()
    {
        Identity = new ApiClient(TestConfig.IdentityBaseUrl);
        UserBff = new ApiClient(TestConfig.UserBffBaseUrl);
        AdminBff = new ApiClient(TestConfig.AdminBffBaseUrl);
        RunId = Guid.NewGuid().ToString("N")[..12];
    }

    /// <summary>Registers + confirms a player and returns their userId.</summary>
    protected Task<Guid> RegisterPlayerAsync(string email, string displayName) =>
        Auth.RegisterAndConfirmAsync(Identity, TestConfig.IdentityConnectionString, email, "Password123", displayName);

    /// <summary>Logs a player in through the BFF, returning a cookie-carrying client.</summary>
    protected Task<HttpClient> LoginAsync(string email) =>
        Auth.LoginThroughBffAsync(Identity, UserBff, email, "Password123");

    /// <summary>Logs an admin in through the Admin BFF, returning a cookie-carrying client.</summary>
    protected Task<HttpClient> LoginAdminAsync(string email) =>
        Auth.LoginThroughBffAsync(Identity, AdminBff, email, "Password123");
}
