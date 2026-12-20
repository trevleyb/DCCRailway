using System.Text;
using System.Text.RegularExpressions;

namespace DCCRailway.Web.Editing;

/// <summary>The common patterns a guided form writes: a signal protecting a block, and a signal at a facing turnout.</summary>
public enum RuleTemplate { Block, Turnout }

/// <summary>
/// The common patterns written as rule-book text, as the demo book has them: <see cref="RuleTemplate.Block"/>
/// <c>pattern name(next, nextSignal)</c> and <see cref="RuleTemplate.Turnout"/>
/// <c>pattern name(next, turnout, diverging, nextSignal, divSignal)</c>, one aspect per case. Pure logic.
/// </summary>
public static partial class RuleTemplates {
    /// <summary>The words for each case, in the order <see cref="Text"/> takes their aspects.</summary>
    public static IReadOnlyList<string> Cases(RuleTemplate t) => t == RuleTemplate.Block
        ? ["When the block ahead is occupied", "When the next signal shows stop", "Otherwise"]
        : ["When the turnout's position is not known", "Normal, and the block ahead is occupied", "Normal, and the next signal shows stop",
           "Normal, otherwise", "Thrown, and the diverging block is occupied", "Thrown, and its next signal shows stop", "Thrown, otherwise"];

    /// <summary>
    /// The pattern <paramref name="name"/> as text, each case giving the aspect of <paramref name="aspects"/> at its place in
    /// <see cref="Cases"/>; "the next signal shows stop" is written <c>is {stop}</c>. The arrows line up within the pattern.
    /// </summary>
    public static string Text(RuleTemplate t, string name, string stop, IReadOnlyList<string> givenAspects) {
        var cases = Cases(t);
        if (givenAspects.Count != cases.Count) throw new ArgumentException($"{cases.Count} aspects are needed", nameof(givenAspects));
        var aspects = givenAspects.Select(Aspect).ToList();
        stop = Aspect(stop);
        (string Condition, string? Aspect)[] lines = t == RuleTemplate.Block
            ? [($"  when next is occupied", aspects[0]), ($"  when nextSignal is {stop}", aspects[1]), ("  otherwise", aspects[2])]
            : [("  when turnout is unknown", aspects[0]),
               ("  when turnout is normal", null),
               ("    when next is occupied", aspects[1]), ($"    when nextSignal is {stop}", aspects[2]), ("    otherwise", aspects[3]),
               ("  when turnout is thrown", null),
               ("    when diverging is occupied", aspects[4]), ($"    when divSignal is {stop}", aspects[5]), ("    otherwise", aspects[6])];
        var width = lines.Where(l => l.Aspect is not null).Max(l => l.Condition.Length);
        var text = new StringBuilder();
        text.Append("pattern ").Append(name.Trim()).Append(t == RuleTemplate.Block ? "(next, nextSignal)" : "(next, turnout, diverging, nextSignal, divSignal)").Append('\n');
        foreach (var (condition, aspect) in lines)
            text.Append(aspect is null ? condition : $"{condition.PadRight(width)} -> {aspect}").Append('\n');
        return text.ToString();
    }

    /// <summary>An aspect name as the text writes it: plain words as they are, anything else (or a keyword among them) in quotes.</summary>
    private static string Aspect(string name) {
        var n = name.Trim();
        var plain = PlainWords().IsMatch(n) && !n.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Any(w => Keywords.Contains(w, StringComparer.OrdinalIgnoreCase));
        return plain ? n : "\"" + n.Replace("\"", "", StringComparison.Ordinal) + "\"";
    }

    private static readonly string[] Keywords = ["and", "or", "not", "is", "when", "otherwise"];

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9 _-]*$")]
    private static partial Regex PlainWords();

    /// <summary>Why <paramref name="name"/> cannot name a new pattern of a book whose patterns are <paramref name="patterns"/>; null when it can.</summary>
    public static string? Problem(string name, IEnumerable<string> patterns) {
        var n = name.Trim();
        if (n.Length == 0) return "a pattern needs a name";
        if (!Word().IsMatch(n)) return "the name is one word: letters, digits, - and _";
        return patterns.Any(p => string.Equals(p, n, StringComparison.OrdinalIgnoreCase)) ? $"the book already has a pattern called {n}" : null;
    }

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_-]*$")]
    private static partial Regex Word();
}
