namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// Test run configuration. Two modes:
///   - External (default): tests target an already-running stack (dotnet run on the
///     AppHost). Base URLs come from env vars, falling back to the fixed dev ports.
///   - Managed: Aspire.Hosting.Testing starts/stops the whole AppHost in OneTimeSetUp.
/// </summary>
public static class TestConfig
{
    /// <summary>When true, the test fixture starts the AppHost itself (managed mode).</summary>
    public static bool Managed => string.Equals(
        Environment.GetEnvironmentVariable("E2E_MODE"), "managed", StringComparison.OrdinalIgnoreCase);

    public static string UserBffBaseUrl => Env("E2E_USER_BFF", "http://localhost:5200");
    public static string AdminBffBaseUrl => Env("E2E_ADMIN_BFF", "http://localhost:5300");
    public static string IdentityBaseUrl => Env("E2E_IDENTITY", "http://localhost:5100");
    public static string ChatBaseUrl => Env("E2E_CHAT", "http://localhost:5101");
    public static string GameBaseUrl => Env("E2E_GAME", "http://localhost:5102");
    public static string NotificationBaseUrl => Env("E2E_NOTIFICATION", "http://localhost:5103");
    public static string SeqBaseUrl => Env("E2E_SEQ", "http://localhost:5342");
    public static string ResendStubBaseUrl => Env("E2E_RESEND_STUB", "http://localhost:5400");

    private static string Env(string name, string fallback)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }
}
