using System.Text;

namespace DCCRailway.Service.Rules;

// Formatting rules (the inverse of RuleBookParser; Parse(Format(book)) gives back an equal book, apart from source spans):
//
//  * 2-space indentation, LF line ends, one blank line between sections, a final newline.
//  * Header: every comment in RuleBook.Trivia.Leading is written first, one per line, then book / extends / source / stop
//    (only those that are set). Header strings are double-quoted; a string containing '"' (or a line break) can't be written,
//    so Format throws ArgumentException for such a book, aspect name or comment.
//  * 'aspects' is written only when there are aspects; the '=' of its lines is aligned. A head with two or more lamps is
//    written 'top red + flashing yellow'.
//  * A text pattern writes 'when <condition> -> Aspect', 'otherwise -> Aspect' and 'when <condition>' groups (children one
//    level deeper). The '->' of a run of consecutive rules is aligned. A group with no rules can't be written (InvalidOperationException).
//  * Conditions use as few parentheses as the grammar allows: not binds tighter than and, and tighter than or; and/or chains
//    group to the left, so a right-hand operand of the same kind is parenthesised.
//  * A table pattern writes a header row of slot names ending in 'aspect', then one row per rule, cells padded so the '|' line up.
//    Columns are the pattern's slots in order, unless the rows use slots in another order (then that order); a slot no row
//    uses still gets a column. An absent slot is '-'. A row must be an AND of 'slot is ...' conditions, one per slot (or
//    nothing, for 'otherwise'); anything else throws InvalidOperationException.
//  * '!x/y' in a table cell means "neither x nor y": IsCondition with Values [x, y] and Negated. 'x/y' means "x or y".
//  * Aspect names are written bare unless the parser needs quotes:
//      - after '->' and in definitions: when the name contains any of ( ) , = + | " → # or '->', or has leading/trailing space;
//      - in conditions, also when it contains the word and / or / not, or whitespace other than single spaces;
//      - in table condition cells, also when it contains '/', starts with '!', or is exactly '-'.
//  * Comments: Leading comments go on their own lines above the node at the node's indentation ('#' alone for an empty one);
//    Trailing goes after the line as '  # text'. Table-row comments follow the same rule; comments from a table's header row
//    were attached to its first row by the parser, so they come out between the header row and that row.
//    RuleBook.EndComments are written last, after a blank line.
public static class RuleBookFormatter
{
    private const string Indent = "  ";

    public static string Format(RuleBook book)
    {
        ArgumentNullException.ThrowIfNull(book);
        var sb = new StringBuilder();

        WriteComments(sb, book.Trivia.Leading, 0);
        sb.Append("book ").Append(HeaderString(book.Name)).Append('\n');
        if (book.Extends != null) sb.Append("extends ").Append(HeaderString(book.Extends)).Append('\n');
        if (book.Source != null) sb.Append("source ").Append(HeaderString(book.Source)).Append('\n');
        if (book.Stop != null) sb.Append("stop ").Append(HeaderString(book.Stop)).Append('\n');

        if (book.Aspects.Count > 0)
        {
            sb.Append("\naspects\n");
            WriteAspects(sb, book.Aspects);
        }

        foreach (var pattern in book.Patterns)
        {
            sb.Append('\n');
            WritePattern(sb, pattern);
        }

        if (book.EndComments.Count > 0)
        {
            sb.Append('\n');
            WriteComments(sb, book.EndComments, 0);
        }

        return sb.ToString();
    }

    // ---------------------------------------------------------------- pieces

    private static string HeaderString(string text)
    {
        RejectUnwritable(text, "header text");
        return "\"" + text + "\"";
    }

    private static void RejectUnwritable(string text, string what)
    {
        if (text.Contains('"') || text.Contains('\n') || text.Contains('\r'))
            throw new ArgumentException($"The {what} {Describe(text)} contains a double quote or a line break, which the rule-book text form can't write.");
    }

    private static string Describe(string text) => "'" + text.Replace("\r", "\\r").Replace("\n", "\\n") + "'";

    private static void WriteComments(StringBuilder sb, IReadOnlyList<string> comments, int level)
    {
        foreach (var comment in comments)
        {
            if (comment.Contains('\n') || comment.Contains('\r'))
                throw new ArgumentException($"The comment {Describe(comment)} contains a line break, which the rule-book text form can't write.");
            sb.Append(Pad(level)).Append(CommentText(comment)).Append('\n');
        }
    }

    private static string CommentText(string comment) => comment.Length == 0 ? "#" : "# " + comment;

    private static void EndLine(StringBuilder sb, Trivia trivia)
    {
        if (trivia.Trailing != null)
        {
            if (trivia.Trailing.Contains('\n') || trivia.Trailing.Contains('\r'))
                throw new ArgumentException($"The comment {Describe(trivia.Trailing)} contains a line break, which the rule-book text form can't write.");
            sb.Append("  ").Append(CommentText(trivia.Trailing));
        }

        sb.Append('\n');
    }

    private static string Pad(int level) => string.Concat(Enumerable.Repeat(Indent, level));

    // ---------------------------------------------------------------- aspect names

    private static readonly char[] Special = ['(', ')', ',', ':', '=', '+', '|', '"', '→', '#'];

    private static bool NeedsQuotesBasic(string name) =>
        name != name.Trim() || name.IndexOfAny(Special) >= 0 || name.Contains("->", StringComparison.Ordinal);

    private static bool NeedsQuotesInCondition(string name) =>
        NeedsQuotesBasic(name)
        || name.Any(c => char.IsWhiteSpace(c) && c != ' ') || name.Contains("  ", StringComparison.Ordinal)
        || name.Split(' ').Any(w => ConditionWords.Contains(w, StringComparer.OrdinalIgnoreCase));

    // Words that end or restructure a bare value in a condition: `s is Stop or Track is Clear` would test slot Track.
    private static readonly string[] ConditionWords = ["and", "or", "not", "is"];

    private static bool NeedsQuotesInCell(string name) =>
        NeedsQuotesInCondition(name) || name.Contains('/') || name.StartsWith('!') || name == "-";

    private static string AspectName(string name, Func<string, bool> needsQuotes)
    {
        RejectUnwritable(name, "aspect name");
        if (name.Trim().Length == 0)
            throw new ArgumentException("An aspect name can't be empty.");
        return needsQuotes(name) ? "\"" + name + "\"" : name;
    }

    private static string AspectRef(string name) => AspectName(name, NeedsQuotesBasic);

    // ---------------------------------------------------------------- aspects

    private static void WriteAspects(StringBuilder sb, IReadOnlyList<AspectDef> aspects)
    {
        var names = aspects.Select(a => AspectRef(a.Name)).ToList();
        var width = names.Max(n => n.Length);
        for (var i = 0; i < aspects.Count; i++)
        {
            var aspect = aspects[i];
            if (aspect.Heads.Count == 0 || aspect.Heads.Any(h => h.Lamps.Count == 0))
                throw new InvalidOperationException($"Aspect '{aspect.Name}' needs at least one head, and every head at least one lamp.");

            WriteComments(sb, aspect.Trivia.Leading, 1);
            sb.Append(Indent).Append(names[i].PadRight(width)).Append(" = ")
                .Append(string.Join(", ", aspect.Heads.Select(h => h.Head + " " + string.Join(" + ", h.Lamps.Select(Lamp)))));
            EndLine(sb, aspect.Trivia);
        }
    }

    private static string Lamp(LampSetting lamp) => (lamp.Mode == LampMode.Flash ? "flashing " : "") + lamp.Colour;

    // ---------------------------------------------------------------- patterns

    private static void WritePattern(StringBuilder sb, PatternDef pattern)
    {
        WriteComments(sb, pattern.Trivia.Leading, 0);
        sb.Append(pattern.Form == PatternForm.Table ? "table " : "pattern ").Append(pattern.Name)
            .Append('(').Append(string.Join(", ", pattern.Slots.Select(s => SlotHeader(pattern, s)))).Append(')');
        EndLine(sb, pattern.Trivia);

        if (pattern.Form == PatternForm.Table) WriteTableBody(sb, pattern);
        else WriteRules(sb, pattern.Body, 1);
    }

    /// <summary><c>name</c>, or <c>name: kind</c> when the header declares the slot's kind.</summary>
    private static string SlotHeader(PatternDef pattern, string slot) =>
        pattern.DeclaredKinds != null && pattern.DeclaredKinds.TryGetValue(slot, out var kind)
            ? $"{slot}: {kind.ToString().ToLowerInvariant()}"
            : slot;

    private static void WriteRules(StringBuilder sb, IReadOnlyList<RuleNode> nodes, int level)
    {
        var i = 0;
        while (i < nodes.Count)
        {
            if (nodes[i] is WhenGroup group)
            {
                if (group.Body.Count == 0)
                    throw new InvalidOperationException("A 'when' group with no rules inside can't be written.");
                WriteComments(sb, group.Trivia.Leading, level);
                sb.Append(Pad(level)).Append("when ");
                WriteCondition(sb, group.When, 1);
                EndLine(sb, group.Trivia);
                WriteRules(sb, group.Body, level + 1);
                i++;
                continue;
            }

            // A run of one-line rules, with the '->' aligned.
            var end = i;
            while (end < nodes.Count && nodes[end] is not WhenGroup) end++;
            var lefts = new List<string>();
            for (var k = i; k < end; k++)
            {
                if (nodes[k] is WhenRule rule)
                {
                    var cond = new StringBuilder("when ");
                    WriteCondition(cond, rule.When, 1);
                    lefts.Add(cond.ToString());
                }
                else lefts.Add("otherwise");
            }

            var width = lefts.Max(l => l.Length);
            for (var k = i; k < end; k++)
            {
                var node = nodes[k];
                var aspect = node is WhenRule w ? w.Aspect : ((OtherwiseRule)node).Aspect;
                WriteComments(sb, node.Trivia.Leading, level);
                sb.Append(Pad(level)).Append(lefts[k - i].PadRight(width)).Append(" -> ").Append(AspectRef(aspect));
                EndLine(sb, node.Trivia);
            }

            i = end;
        }
    }

    // ---------------------------------------------------------------- conditions

    private const int PrecOr = 1, PrecAnd = 2, PrecNot = 3, PrecIs = 4;

    private static int Precedence(Condition c) => c switch
    {
        OrCondition => PrecOr,
        AndCondition => PrecAnd,
        NotCondition => PrecNot,
        _ => PrecIs
    };

    /// <summary>Writes <paramref name="c"/>, in parentheses when it binds looser than <paramref name="minimum"/>.</summary>
    private static void WriteCondition(StringBuilder sb, Condition c, int minimum)
    {
        var parens = Precedence(c) < minimum;
        if (parens) sb.Append('(');
        switch (c)
        {
            case OrCondition o:
                WriteCondition(sb, o.Left, PrecOr);
                sb.Append(" or ");
                WriteCondition(sb, o.Right, PrecAnd);
                break;
            case AndCondition a:
                WriteCondition(sb, a.Left, PrecAnd);
                sb.Append(" and ");
                WriteCondition(sb, a.Right, PrecNot);
                break;
            case NotCondition n:
                sb.Append("not ");
                WriteCondition(sb, n.Inner, PrecNot);
                break;
            case IsCondition i:
                if (i.Values.Count == 0) throw new InvalidOperationException($"The condition on slot '{i.Slot}' has no values.");
                sb.Append(i.Slot).Append(" is ").Append(i.Negated ? "not " : "")
                    .Append(string.Join(" or ", i.Values.Select(v => AspectName(v, NeedsQuotesInCondition))));
                break;
            default:
                throw new InvalidOperationException($"Unknown condition type {c.GetType().Name}.");
        }

        if (parens) sb.Append(')');
    }

    // ---------------------------------------------------------------- tables

    private sealed record TableRow(IReadOnlyDictionary<string, IsCondition> Cells, IReadOnlyList<string> Order, string Aspect, Trivia Trivia);

    private static void WriteTableBody(StringBuilder sb, PatternDef pattern)
    {
        var rows = pattern.Body.Select(node => ToRow(node, pattern)).ToList();
        var columns = ColumnOrder(pattern, rows);

        var grid = new List<string[]> { columns.Append("aspect").ToArray() };
        foreach (var row in rows)
            grid.Add(columns.Select(c => row.Cells.TryGetValue(c, out var cond) ? Cell(cond) : "-").Append(AspectRef(row.Aspect)).ToArray());

        var widths = new int[columns.Count + 1];
        foreach (var line in grid)
            for (var c = 0; c < line.Length; c++)
                widths[c] = Math.Max(widths[c], line[c].Length);

        string Row(string[] cells) => string.Join(" | ", cells.Select((cell, c) => c == cells.Length - 1 ? cell : cell.PadRight(widths[c])));

        sb.Append(Indent).Append(Row(grid[0])).Append('\n');
        for (var r = 0; r < rows.Count; r++)
        {
            WriteComments(sb, rows[r].Trivia.Leading, 1);
            sb.Append(Indent).Append(Row(grid[r + 1]));
            EndLine(sb, rows[r].Trivia);
        }
    }

    private static TableRow ToRow(RuleNode node, PatternDef pattern)
    {
        var leaves = new List<IsCondition>();
        string aspect;
        switch (node)
        {
            case WhenRule rule:
                Collect(rule.When, leaves, pattern);
                aspect = rule.Aspect;
                break;
            case OtherwiseRule otherwise:
                aspect = otherwise.Aspect;
                break;
            default:
                throw new InvalidOperationException($"Table '{pattern.Name}' has a rule that is not a row: a table holds only 'when' rules and 'otherwise'.");
        }

        var cells = new Dictionary<string, IsCondition>();
        foreach (var leaf in leaves)
        {
            if (!pattern.Slots.Contains(leaf.Slot))
                throw new InvalidOperationException($"Table '{pattern.Name}' has a row on '{leaf.Slot}', which is not one of its slots.");
            if (!cells.TryAdd(leaf.Slot, leaf))
                throw new InvalidOperationException($"Table '{pattern.Name}' has a row that tests '{leaf.Slot}' twice, which a table row can't say.");
        }

        return new TableRow(cells, leaves.Select(l => l.Slot).ToList(), aspect, node.Trivia);
    }

    private static void Collect(Condition c, List<IsCondition> into, PatternDef pattern)
    {
        switch (c)
        {
            case AndCondition a:
                Collect(a.Left, into, pattern);
                Collect(a.Right, into, pattern);
                break;
            case IsCondition { Values.Count: > 0 } i:
                into.Add(i);
                break;
            default:
                throw new InvalidOperationException($"Table '{pattern.Name}' has a row that isn't a simple 'slot is value' AND, so it can't be written as a table row.");
        }
    }

    /// <summary>The slots in pattern order, adjusted only when the rows list their slots in a different order (the parser ANDs cells in column order).</summary>
    private static List<string> ColumnOrder(PatternDef pattern, List<TableRow> rows)
    {
        var after = new HashSet<(string Before, string After)>();
        foreach (var row in rows)
            for (var k = 1; k < row.Order.Count; k++)
                after.Add((row.Order[k - 1], row.Order[k]));

        var remaining = pattern.Slots.Distinct().ToList();
        var order = new List<string>();
        while (remaining.Count > 0)
        {
            var next = remaining.FirstOrDefault(s => !remaining.Any(other => after.Contains((other, s))));
            if (next == null)
                throw new InvalidOperationException($"Table '{pattern.Name}' has rows that list their slots in conflicting orders, so no column order reproduces them.");
            order.Add(next);
            remaining.Remove(next);
        }

        return order;
    }

    private static string Cell(IsCondition condition) =>
        (condition.Negated ? "!" : "") + string.Join("/", condition.Values.Select(v => AspectName(v, NeedsQuotesInCell)));
}
