using FluentAssertions;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// A check that collects what it finds names every problem when it fails: a collection's <c>BeEmpty</c> names only its
/// first item, which hides the rest.
/// </summary>
public static class ProblemAssertions
{
    public static void ShouldBeNone(this IEnumerable<string> problems, string because = "") =>
        string.Join(Environment.NewLine, problems).Should().BeEmpty(because);
}
