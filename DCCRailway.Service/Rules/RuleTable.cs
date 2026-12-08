using System.Text;

namespace DCCRailway.Service.Rules;

/// <summary>
/// One row of a generated table. <see cref="Cells"/> has a cell per column: <c>-</c> when every value of that slot
/// applies, otherwise the applying values joined with <c>/</c> (<c>?</c> is unknown). <see cref="Line"/> is the line of
/// the rule that decides these cases, or null when no rule does and the signal falls to the book's stop.
/// </summary>
public sealed record RuleTableRow(IReadOnlyList<string> Cells, string Aspect, int? Line);

/// <summary>
/// <see cref="Rows"/> hold one or more rows per reachable rule in rule-line order; <see cref="Uncovered"/> the cases no
/// rule covers; <see cref="Unreachable"/> the rules no case reaches. When the pattern has too many combinations to
/// enumerate, <see cref="TooLarge"/> is set and the lists are empty.
/// </summary>
public sealed record RuleTableResult(IReadOnlyList<string> Columns, IReadOnlyList<RuleTableRow> Rows,
    IReadOnlyList<RuleTableRow> Uncovered, IReadOnlyList<SourceSpan> Unreachable, bool TooLarge);

/// <summary>Prints a pattern as a table by running every combination of slot values through the evaluator.</summary>
public static class RuleTable
{
    public const int MaxCombinations = 100_000;

    private const string UnknownCell = "?";

    /// <summary>
    /// Enumerates blocks (clear, occupied, unknown), turnouts (normal, thrown, unknown) and signals
    /// (<paramref name="signalSlotAspects"/> plus unknown) and evaluates each combination.
    /// <paramref name="unknownSignalAs"/> is handed to the evaluator unchanged.
    /// </summary>
    public static RuleTableResult Build(CompiledPattern p, ResolvedBook book, Func<string, IReadOnlyList<string>> signalSlotAspects,
        Func<string, string>? unknownSignalAs = null)
    {
        var columns = p.Slots.Keys.ToList();
        var values = columns.Select(c => ValuesOf(c, p.Slots[c], signalSlotAspects)).ToList();

        if (TooMany(values.Select(v => v.Length)))
            return new RuleTableResult(columns, [], [], [], true);

        // Group the combinations by the rule that decides them (null = none), each as a tuple of value indices.
        var groups = new Dictionary<SourceSpan, List<int[]>>();
        var uncovered = new List<int[]>();
        var uncoveredAspect = book.StopAspect;
        var reached = new HashSet<SourceSpan>();
        foreach (var combo in Combinations(values.Select(v => v.Length).ToArray()))
        {
            var outcome = RuleEvaluator.Evaluate(p, book, slot =>
            {
                var i = columns.IndexOf(slot);
                return new SlotValue(p.Slots[slot], values[i][combo[i]].Value);
            }, unknownSignalAs);

            if (outcome.Rule is { } rule)
            {
                reached.Add(rule);
                if (!groups.TryGetValue(rule, out var list)) groups[rule] = list = [];
                list.Add(combo);
            }
            else
            {
                uncoveredAspect = outcome.Aspect;
                uncovered.Add(combo);
            }
        }

        // The aspect belongs to the rule, so every combination in a group shows the same one.
        var aspectOf = new Dictionary<SourceSpan, string>();
        foreach (var rule in AllRules(p.Body)) aspectOf[rule.Span] = AspectOfRule(rule);

        var rows = new List<RuleTableRow>();
        foreach (var (rule, combos) in groups.OrderBy(g => g.Key.Line).ThenBy(g => g.Key.Column))
        {
            var aspect = book.CanonicalAspect(aspectOf[rule]) ?? book.StopAspect;
            rows.AddRange(Cover(combos, values).Select(box => ToRow(box, values, aspect, rule.Line)));
        }

        var uncoveredRows = Cover(uncovered, values).Select(box => ToRow(box, values, uncoveredAspect, null)).ToList();
        var unreachable = AllRules(p.Body).Select(r => r.Span).Where(s => !reached.Contains(s)).ToList();
        return new RuleTableResult(columns, rows, uncoveredRows, unreachable, false);
    }

    /// <summary>Aligned text: a header, the rows, then the uncovered cases and unreachable rules when there are any.</summary>
    public static string Render(RuleTableResult r)
    {
        if (r.TooLarge) return $"too many combinations to tabulate (more than {MaxCombinations})\n";

        var all = r.Rows.Concat(r.Uncovered).ToList();
        var widths = r.Columns.Select((c, i) => all.Select(row => row.Cells[i].Length).Prepend(c.Length).Max()).ToArray();
        var aspectWidth = all.Select(row => row.Aspect.Length).Prepend("aspect".Length).Max();

        var sb = new StringBuilder();
        void Line(IReadOnlyList<string> cells, string aspect, string? line, string indent = "")
        {
            var text = new StringBuilder(indent);
            for (var i = 0; i < cells.Count; i++) text.Append(cells[i].PadRight(widths[i])).Append("  ");
            text.Append("→ ").Append(aspect.PadRight(aspectWidth));
            if (line != null) text.Append("  ").Append(line);
            sb.Append(text.ToString().TrimEnd()).Append('\n');
        }

        Line(r.Columns, "aspect", "line");
        foreach (var row in r.Rows) Line(row.Cells, row.Aspect, row.Line?.ToString());

        if (r.Uncovered.Count > 0)
        {
            sb.Append($"uncovered (falls to {r.Uncovered[0].Aspect}):\n");
            foreach (var row in r.Uncovered) Line(row.Cells, row.Aspect, null, "  ");
        }

        if (r.Unreachable.Count > 0)
            sb.Append("unreachable rules: ").Append(string.Join(", ", r.Unreachable.Select(s => $"line {s.Line}"))).Append('\n');

        return sb.ToString();
    }

    private static (string Name, string? Value)[] ValuesOf(string slot, SlotKind kind, Func<string, IReadOnlyList<string>> signalSlotAspects)
    {
        IEnumerable<string> known = kind switch
        {
            SlotKind.Block => [SlotWords.Clear, SlotWords.Occupied],
            SlotKind.Turnout => [SlotWords.Normal, SlotWords.Thrown],
            _ => signalSlotAspects(slot)
        };
        return known.Select(v => (v, (string?)v)).Append((UnknownCell, null)).ToArray();
    }

    /// <summary>True when the product of the counts exceeds <see cref="MaxCombinations"/>; stops multiplying as soon as it does.</summary>
    private static bool TooMany(IEnumerable<int> counts)
    {
        long product = 1;
        foreach (var count in counts)
        {
            product *= count;
            if (product > MaxCombinations) return true;
        }

        return false;
    }

    /// <summary>Every tuple of value indices, the last column varying fastest.</summary>
    private static IEnumerable<int[]> Combinations(int[] counts)
    {
        var current = new int[counts.Length];
        while (true)
        {
            yield return (int[])current.Clone();
            var i = counts.Length - 1;
            while (i >= 0 && ++current[i] == counts[i]) current[i--] = 0;
            if (i < 0) yield break;
        }
    }

    // A box: for each column, the set of value indices that apply.
    private static List<HashSet<int>[]> Cover(List<int[]> combos, List<(string Name, string? Value)[]> values)
    {
        // Greedy: take the first combination left, widen it one value at a time while every combination in the widened
        // box is still left to cover, then remove the box. Each combination ends up in exactly one box.
        var left = new HashSet<string>(combos.Select(Key));
        var boxes = new List<HashSet<int>[]>();
        foreach (var combo in combos)
        {
            if (!left.Contains(Key(combo))) continue;

            var box = combo.Select(i => new HashSet<int> { i }).ToArray();
            for (var column = 0; column < box.Length; column++)
                for (var value = 0; value < values[column].Length; value++)
                {
                    if (box[column].Contains(value)) continue;
                    if (Slab(box, column, value).All(c => left.Contains(Key(c)))) box[column].Add(value);
                }

            foreach (var c in Slab(box, -1, 0)) left.Remove(Key(c));
            boxes.Add(box);
        }

        return boxes;
    }

    private static string Key(int[] combo) => string.Join(",", combo);

    // The combinations of the box, with `column` pinned to `value` (column -1: the whole box).
    private static IEnumerable<int[]> Slab(HashSet<int>[] box, int column, int value)
    {
        IEnumerable<int[]> acc = [new int[box.Length]];
        for (var i = 0; i < box.Length; i++)
        {
            var at = i;
            IEnumerable<int> options = at == column ? [value] : box[at].Order();
            acc = acc.SelectMany(prefix => options.Select(o => { var c = (int[])prefix.Clone(); c[at] = o; return c; })).ToList();
        }

        return acc;
    }

    private static RuleTableRow ToRow(HashSet<int>[] box, List<(string Name, string? Value)[]> values, string aspect, int? line) =>
        new(box.Select((set, i) => set.Count == values[i].Length
            ? "-"
            : string.Join("/", set.Order().Select(v => values[i][v].Name))).ToList(), aspect, line);

    private static IEnumerable<RuleNode> AllRules(IEnumerable<RuleNode> nodes)
    {
        foreach (var node in nodes)
            switch (node)
            {
                case WhenGroup group:
                    foreach (var inner in AllRules(group.Body)) yield return inner;
                    break;
                default:
                    yield return node;
                    break;
            }
    }

    private static string AspectOfRule(RuleNode rule) => rule switch
    {
        WhenRule w => w.Aspect,
        OtherwiseRule o => o.Aspect,
        _ => throw new InvalidOperationException($"{rule.GetType().Name} is not a rule")
    };
}
