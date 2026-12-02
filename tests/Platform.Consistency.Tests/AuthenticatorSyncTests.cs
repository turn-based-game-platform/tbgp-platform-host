using FluentAssertions;
using NUnit.Framework;

namespace TurnBasedGame.Platform.Consistency.Tests;

/// <summary>
/// The E2E suite plays a passkey's device with a copy of the Identity Service's own software authenticator — the suite
/// references no project. This holds the copy equal to the service's, its namespace aside, so a change of the one is made
/// in the other too. No stack is needed.
/// </summary>
[TestFixture]
public sealed class AuthenticatorSyncTests
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "Authenticators");

    [Test]
    public void TheE2ESuitesAuthenticator_ShouldBeTheIdentityServicesOwn() =>
        Code("E2E").Should().Be(Code("Identity"), "the suite's copy changes with the service's");

    // The file's text, its line endings (a checkout writes CRLF) and its namespace's line aside.
    private static string Code(string side) =>
        string.Join('\n', File.ReadAllText(Path.Combine(Folder, side, "SoftwareAuthenticator.cs"))
            .ReplaceLineEndings("\n")
            .Split('\n')
            .Where(line => !line.StartsWith("namespace ", StringComparison.Ordinal)));
}
