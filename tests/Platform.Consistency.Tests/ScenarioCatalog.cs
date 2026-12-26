using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace TurnBasedGame.Platform.Consistency.Tests;

/// <summary>An endpoint a step is served by: <c>service METHOD /path</c>.</summary>
public sealed record Endpoint(string Service, string Method, string Path)
{
    public override string ToString() => $"{Service} {Method} {Path}";
}

/// <summary>A command of a service's program a step is served by — an operator's, on the server: <c>service --flag</c>.</summary>
public sealed record ProgramCommand(string Service, string Flag)
{
    public override string ToString() => $"{Service} {Flag}";
}

/// <summary>An integration event a step raises and the pushes it leads to.</summary>
public sealed record EventPushes(string Event, IReadOnlyList<string> Pushes);

/// <summary>
/// One step a player, an admin, the owner or the system takes from a ready state: the operations that serve it, and the
/// calls its app makes to a BFF (<see cref="Calls"/>) — what the BFF's document names, the operations it proxies among them.
/// </summary>
public sealed record ActionRow(
    string Id,
    string Actor,
    IReadOnlyList<Endpoint> Calls,
    IReadOnlyList<Endpoint> ServedBy,
    IReadOnlyList<ProgramCommand> Commands,
    IReadOnlyList<EventPushes> Events,
    IReadOnlyList<string> ProvenBy,
    string Status)
{
    /// <summary>Whether the step works today; any other status names the release that brings it.</summary>
    public bool Done => Status == ScenarioCatalog.DoneStatus;
}

/// <summary>A chain of steps from registration to an outcome, proven by one E2E test (<c>Class.Method</c>).</summary>
public sealed record JourneyRow(string Id, IReadOnlyList<string> Steps, string E2ETest, string Status);

/// <summary>
/// The scenario catalog — <c>SCENARIOS.md</c> at the repository root, copied next to the tests — read into rows. Only the
/// columns a machine checks are read; a cell that does not follow its format is a problem naming the row and the column,
/// never a row silently skipped.
/// </summary>
public sealed class ScenarioCatalog
{
    public const string DoneStatus = "done";

    /// <summary>The written form of "nothing" in a machine-read cell.</summary>
    public const string None = "—";

    private static readonly string[] ActionColumns =
        ["ID", "Actor", "Action", "Precondition", "Actor calls", "Served by", "Events → pushes", "Proven by", "Status"];

    private static readonly string[] JourneyColumns = ["ID", "Journey", "Steps", "E2E test", "Status"];

    private static readonly HashSet<string> Actors = ["Player", "Admin", "Owner", "System"];

    // A step works today or names the release that brings it: a later release has a name, its number comes when the work
    // on it starts.
    private static readonly HashSet<string> Statuses =
        [DoneStatus, "Account", "Chat", "First game", "Analytics", "Games", "In touch", "Groups", "Lobby", "Admin panel", "Opening", "Progression"];

    private static readonly Regex IdPattern = new(@"^[A-Z]+-\d{2}$", RegexOptions.Compiled);
    private static readonly Regex EndpointPattern = new(@"^(?<service>[a-z][a-z-]*) (?<method>GET|POST|PUT|PATCH|DELETE) (?<path>/\S*)$", RegexOptions.Compiled);
    private static readonly Regex CommandPattern = new(@"^(?<service>[a-z][a-z-]*) (?<flag>--[a-z][a-z-]*)$", RegexOptions.Compiled);

    // A call to a BFF inside the prose of "Actor calls": the BFF, the method and the path up to a space, a punctuation mark
    // of the prose or a query.
    private static readonly Regex CallPattern = new(@"(?<service>user-bff|admin-bff) (?<method>GET|POST|PUT|PATCH|DELETE) (?<path>/[^\s,;)?]*)", RegexOptions.Compiled);
    private static readonly Regex EventPattern = new(@"^(?<event>[A-Z][A-Za-z]*Event)(?: → (?<pushes>.+))?$", RegexOptions.Compiled);
    private static readonly Regex PushPattern = new(@"^On[A-Z][A-Za-z]*$", RegexOptions.Compiled);
    private static readonly Regex NamePattern = new(@"^[A-Z][A-Za-z0-9]*$", RegexOptions.Compiled);
    private static readonly Regex TestPattern = new(@"^[A-Z][A-Za-z0-9]*\.[A-Z][A-Za-z0-9_]*$", RegexOptions.Compiled);

    public required IReadOnlyList<ActionRow> Actions { get; init; }
    public required IReadOnlyList<JourneyRow> Journeys { get; init; }
    public required IReadOnlyList<string> Problems { get; init; }

    public static ScenarioCatalog Load(string path)
    {
        var pipeline = new MarkdownPipelineBuilder().UsePipeTables().Build();
        var document = Markdown.Parse(File.ReadAllText(path), pipeline);
        var tables = document.Descendants<Table>().Select(ReadTable).ToList();
        var problems = new List<string>();

        var actions = tables.SingleOrDefault(t => t.Header.SequenceEqual(ActionColumns));
        var journeys = tables.SingleOrDefault(t => t.Header.SequenceEqual(JourneyColumns));
        if (actions is null)
        {
            problems.Add($"no table with the columns: {string.Join(" | ", ActionColumns)}");
        }

        if (journeys is null)
        {
            problems.Add($"no table with the columns: {string.Join(" | ", JourneyColumns)}");
        }

        return new ScenarioCatalog
        {
            Actions = actions?.Rows.Select(r => ReadAction(r, problems)).ToList() ?? [],
            Journeys = journeys?.Rows.Select(r => ReadJourney(r, problems)).ToList() ?? [],
            Problems = problems,
        };
    }

    private static ActionRow ReadAction(IReadOnlyList<string> cells, List<string> problems)
    {
        var id = cells[0];
        Check(IdPattern.IsMatch(id), id, "ID", id, problems);
        Check(Actors.Contains(cells[1]), id, "Actor", cells[1], problems);
        var status = cells[8];
        Check(Statuses.Contains(status), id, "Status", status, problems);

        var calls = CallPattern.Matches(cells[4])
            .Select(match => new Endpoint(match.Groups["service"].Value, match.Groups["method"].Value, match.Groups["path"].Value))
            .ToList();

        var servedBy = new List<Endpoint>();
        var commands = new List<ProgramCommand>();
        foreach (var line in Lines(cells[5]))
        {
            if (EndpointPattern.Match(line) is { Success: true } endpoint)
            {
                servedBy.Add(new Endpoint(endpoint.Groups["service"].Value, endpoint.Groups["method"].Value, endpoint.Groups["path"].Value));
            }
            else if (CommandPattern.Match(line) is { Success: true } command)
            {
                commands.Add(new ProgramCommand(command.Groups["service"].Value, command.Groups["flag"].Value));
            }
            else
            {
                Check(false, id, "Served by", line, problems);
            }
        }

        var events = new List<EventPushes>();
        foreach (var line in Lines(cells[6]))
        {
            var match = EventPattern.Match(line);
            if (!Check(match.Success, id, "Events → pushes", line, problems))
            {
                continue;
            }

            var pushes = match.Groups["pushes"].Success
                ? match.Groups["pushes"].Value.Split(',', StringSplitOptions.TrimEntries)
                : [];
            foreach (var push in pushes)
            {
                Check(PushPattern.IsMatch(push), id, "Events → pushes", push, problems);
            }

            events.Add(new EventPushes(match.Groups["event"].Value, pushes));
        }

        var provenBy = cells[7] == None ? [] : cells[7].Split(';', StringSplitOptions.TrimEntries);
        foreach (var name in provenBy)
        {
            Check(NamePattern.IsMatch(name), id, "Proven by", name, problems);
        }

        return new ActionRow(id, cells[1], calls, servedBy, commands, events, provenBy, status);
    }

    private static JourneyRow ReadJourney(IReadOnlyList<string> cells, List<string> problems)
    {
        var id = cells[0];
        Check(IdPattern.IsMatch(id), id, "ID", id, problems);
        var steps = cells[2].Split('→', StringSplitOptions.TrimEntries);
        foreach (var step in steps)
        {
            Check(IdPattern.IsMatch(step), id, "Steps", step, problems);
        }

        Check(TestPattern.IsMatch(cells[3]), id, "E2E test", cells[3], problems);
        Check(Statuses.Contains(cells[4]), id, "Status", cells[4], problems);
        return new JourneyRow(id, steps, cells[3], cells[4]);
    }

    /// <summary>A machine-read cell's values, one per line; the "nothing" mark is no value.</summary>
    private static IEnumerable<string> Lines(string cell) => cell == None
        ? []
        : cell.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static bool Check(bool ok, string row, string column, string value, List<string> problems)
    {
        if (!ok)
        {
            problems.Add($"{row} / {column}: cannot read \"{value}\"");
        }

        return ok;
    }

    private sealed record RawTable(IReadOnlyList<string> Header, IReadOnlyList<IReadOnlyList<string>> Rows);

    private static RawTable ReadTable(Table table)
    {
        var rows = table.OfType<TableRow>().Select(r => r.OfType<TableCell>().Select(CellText).ToList()).ToList();
        var header = rows[0];

        // A row with a missing cell reads as an empty one, so the check of that column reports it.
        var body = rows.Skip(1)
            .Select(r => (IReadOnlyList<string>)r.Concat(Enumerable.Repeat(string.Empty, Math.Max(0, header.Count - r.Count))).ToList())
            .ToList();
        return new RawTable(header, body);
    }

    /// <summary>A cell's text: code spans without their quotes, a <c>&lt;br&gt;</c> as a line break.</summary>
    private static string CellText(TableCell cell)
    {
        var text = new StringBuilder();
        foreach (var block in cell)
        {
            if (block is LeafBlock { Inline: { } inline })
            {
                Append(inline, text);
            }
        }

        return text.ToString().Trim();
    }

    private static void Append(ContainerInline container, StringBuilder text)
    {
        foreach (var inline in container)
        {
            switch (inline)
            {
                case LiteralInline literal:
                    text.Append(literal.Content.ToString());
                    break;
                case CodeInline code:
                    text.Append(code.Content);
                    break;
                case HtmlInline html when html.Tag.StartsWith("<br", StringComparison.OrdinalIgnoreCase):
                    text.Append('\n');
                    break;
                case LineBreakInline:
                    text.Append(' ');
                    break;
                case ContainerInline inner:
                    Append(inner, text);
                    break;
            }
        }
    }
}
