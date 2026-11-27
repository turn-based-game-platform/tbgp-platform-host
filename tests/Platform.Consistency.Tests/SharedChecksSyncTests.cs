using FluentAssertions;
using NUnit.Framework;
using TurnBasedGame.Platform.E2E.Tests;

namespace TurnBasedGame.Platform.Consistency.Tests;

/// <summary>
/// The E2E suite builds under the platform's shared checks without their package — it reads nuget.org alone — from a copy
/// of their rules (its <c>SharedChecks</c> folder). This holds the copy equal to the package the rest of this repository
/// builds under, so a rule the package changes is changed in the suite too. No stack is needed.
/// </summary>
[TestFixture]
public sealed class SharedChecksSyncTests
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "SharedChecks");

    [Test]
    public void TheE2ESuitesCopy_ShouldBeThePackagesRules()
    {
        var package = Files("Package");
        var copy = Files("E2E");

        copy.Keys.Should().BeEquivalentTo(package.Keys, "the suite copies every file of the rules, and nothing else");
        package.Where(file => copy.TryGetValue(file.Key, out var copied) && copied != file.Value)
            .Select(file => $"{file.Key} differs from the package's")
            .ShouldBeNone();
    }

    // A file's text by its name, its line endings aside: a checkout writes CRLF, a package keeps what it was packed with.
    private static Dictionary<string, string> Files(string side) =>
        Directory.GetFiles(Path.Combine(Folder, side))
            .ToDictionary(file => Path.GetFileName(file), file => File.ReadAllText(file).ReplaceLineEndings("\n"), StringComparer.Ordinal);
}
