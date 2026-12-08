// The scenarios share one running platform — its owner, its limits per address: they run one at a time, whatever a
// fixture may declare.
[assembly: NUnit.Framework.LevelOfParallelism(1)]

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// The addresses of the running stack the suite targets, from the <c>E2E_*</c> variables — by default the local stack's
/// fixed ports; the platform's compose release, on this machine or in its pipeline, gives its edge's. The suite starts
/// nothing itself: it reaches the platform over HTTP only, as an app would.
/// </summary>
public static class TestConfig
{
    public static string UserBffBaseUrl => Env("E2E_USER_BFF", "http://localhost:5200");
    public static string AdminBffBaseUrl => Env("E2E_ADMIN_BFF", "http://localhost:5300");
    public static string IdentityBaseUrl => Env("E2E_IDENTITY", "http://localhost:5100");
    public static string ChatBaseUrl => Env("E2E_CHAT", "http://localhost:5101");
    public static string GameBaseUrl => Env("E2E_GAME", "http://localhost:5102");
    public static string NotificationBaseUrl => Env("E2E_NOTIFICATION", "http://localhost:5103");
    public static string SeqBaseUrl => Env("E2E_SEQ", "http://localhost:5342");
    public static string ResendStubBaseUrl => Env("E2E_RESEND_STUB", "http://localhost:5400");

    /// <summary>
    /// The edge's port of the processes' API documents (its host aside: each process has its own there), or null — the
    /// local stack has no edge, and its processes publish their documents on their own ports.
    /// </summary>
    public static string? ApiDocumentsBaseUrl => Environment.GetEnvironmentVariable("E2E_API_DOCUMENTS") is { Length: > 0 } url ? url : null;

    /// <summary>
    /// How long an access token of the platform under test lives: the local stack's and the localhost release's
    /// lifetime, which the consistency checks hold equal to this, so a wait past it outlives a token for certain.
    /// </summary>
    public static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromSeconds(75);

    private static string Env(string name, string fallback)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }
}
