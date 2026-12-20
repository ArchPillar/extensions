namespace ArchPillar.Extensions.Commands;

// The feature map (docs/commands/internals/feature-tests.md) read as sections of
// rows: each row a promise, the tests that prove it and the NativeAOT sample
// checks that exercise it. Only what FeatureMapTests checks is parsed.
internal sealed class FeatureMap(IReadOnlyList<FeatureSection> sections)
{
    public IReadOnlyList<FeatureSection> Sections { get; } = sections;

    public static FeatureMap Parse(string markdown)
    {
        var sections = new List<FeatureSection>();
        string? heading = null;
        var rows = new List<FeatureRow>();
        foreach (var line in OutsideCodeFences(markdown))
        {
            if (Heading(line) is { } next)
            {
                if (heading is not null)
                {
                    sections.Add(new FeatureSection(heading, rows));
                }

                heading = next;
                rows = [];
            }
            else if (heading is not null && Row(line) is { } row)
            {
                rows.Add(row);
            }
        }

        if (heading is not null)
        {
            sections.Add(new FeatureSection(heading, rows));
        }

        return new FeatureMap(sections);
    }

    // The ## and ### headings of a Markdown file, level included, skipping any
    // inside a fenced code block.
    public static IReadOnlyList<string> Headings(string markdown)
    {
        return [.. OutsideCodeFences(markdown).Select(Heading).OfType<string>()];
    }

    private static IEnumerable<string> OutsideCodeFences(string markdown)
    {
        var inFence = false;
        foreach (var line in markdown.Split('\n'))
        {
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                inFence = !inFence;
            }
            else if (!inFence)
            {
                yield return line.TrimEnd();
            }
        }
    }

    private static string? Heading(string line)
    {
        var isHeading = line.StartsWith("## ", StringComparison.Ordinal)
            || line.StartsWith("### ", StringComparison.Ordinal);
        return isHeading ? line : null;
    }

    // A table row: | promise | proved by | AOT check |. The header and separator
    // rows are not rows. A row that does not split into three cells keeps its
    // text and names nothing, so it fails the "names a test" check.
    private static FeatureRow? Row(string line)
    {
        var isTableBody = line.StartsWith('|')
            && !line.StartsWith("| Promise", StringComparison.Ordinal)
            && !line.StartsWith("| ---", StringComparison.Ordinal);
        if (!isTableBody)
        {
            return null;
        }

        var cells = line.Split('|');
        return cells.Length == 5
            ? new FeatureRow(cells[1].Trim(), Backticked(cells[2]), Backticked(cells[3]))
            : new FeatureRow(line, [], []);
    }

    // `a`, `b` splits on the backticks into "", "a", ", ", "b", "": the names
    // are at the odd positions.
    private static string[] Backticked(string cell)
    {
        return [.. cell.Split('`').Where((_, index) => index % 2 == 1)];
    }
}
