namespace DCCRailway.Service.Rules;

/// <summary>
/// A slot's current value. Null is unknown. Blocks are "clear"/"occupied", turnouts "normal"/"thrown", and a signal
/// is its aspect name.
/// </summary>
public readonly record struct SlotValue(SlotKind Kind, string? Value);

/// <summary>The aspect to show, as written in the book, and the rule that chose it; <see cref="Rule"/> is null when no rule matched (then the aspect is the book's stop).</summary>
public sealed record RuleOutcome(string Aspect, SourceSpan? Rule);

/// <summary>Runs a pattern's rules against slot values: the first matching rule wins.</summary>
public static class RuleEvaluator
{
    /// <summary>
    /// Evaluates <paramref name="pattern"/> as used by <paramref name="book"/> (its stop aspect and aspect spellings).
    /// Rules are tried in order; a group whose children don't match falls through to the next node; when nothing
    /// matches the outcome is the book's stop aspect with no rule.
    /// <para>Unknowns are always the most restrictive reading:</para>
    /// <list type="bullet">
    /// <item>block: <c>is occupied</c> and <c>is unknown</c> match unknown; <c>is clear</c> doesn't;</item>
    /// <item>turnout: only <c>is unknown</c> matches unknown;</item>
    /// <item>a block value other than clear/occupied, or a turnout value other than normal/thrown, is unknown;</item>
    /// <item>signal: an unknown (never set) signal reads as the bound signal's stop aspect, given by
    /// <paramref name="unknownSignalAs"/> (slot name → aspect). When that is null, this book's own stop aspect is used.
    /// Testing a signal slot for <c>unknown</c> is a load error; should such a pattern be evaluated anyway,
    /// <c>is unknown</c> never matches a signal slot, since it always has an aspect.</item>
    /// </list>
    /// <para>The pattern must come from a library loaded without errors: a condition on a slot that has no kind throws.</para>
    /// </summary>
    public static RuleOutcome Evaluate(CompiledPattern pattern, ResolvedBook book, Func<string, SlotValue> slot,
        Func<string, string>? unknownSignalAs = null)
    {
        var context = new Context(pattern, book, slot, unknownSignalAs);
        return Run(pattern.Body, context) ?? new RuleOutcome(book.StopAspect, null);
    }

    private sealed record Context(CompiledPattern Pattern, ResolvedBook Book, Func<string, SlotValue> Slot, Func<string, string>? UnknownSignalAs);

    private static RuleOutcome? Run(IReadOnlyList<RuleNode> nodes, Context context)
    {
        foreach (var node in nodes)
        {
            switch (node)
            {
                case WhenRule rule when Holds(rule.When, context):
                    return Outcome(rule.Aspect, rule.Span, context);
                case WhenGroup group when Holds(group.When, context):
                    if (Run(group.Body, context) is { } inner) return inner;
                    break;      // no child matched: carry on after the group
                case OtherwiseRule otherwise:
                    return Outcome(otherwise.Aspect, otherwise.Span, context);
            }
        }

        return null;
    }

    // A rule naming an aspect the book doesn't have is a load error, so a clean library never gets here with one; if a
    // library with errors is evaluated anyway, show the stop aspect rather than a name the book can't display.
    private static RuleOutcome Outcome(string aspect, SourceSpan span, Context context) =>
        new(context.Book.CanonicalAspect(aspect) ?? context.Book.StopAspect, span);

    // Negation (`is not x`, `!x/y` and `not`) inverts the match AFTER the unknown rules above are applied, so:
    //   `b is not clear` matches an unknown block (unknown is not "clear");
    //   `b is not occupied` does NOT match an unknown block (`is occupied` matches unknown, so its negation can't);
    //   `t is not normal` matches an unknown turnout; `!a/b` matches when none of a, b matches.
    private static bool Holds(Condition condition, Context context) => condition switch
    {
        IsCondition c => Matches(c, context) != c.Negated,
        AndCondition a => Holds(a.Left, context) && Holds(a.Right, context),
        OrCondition o => Holds(o.Left, context) || Holds(o.Right, context),
        NotCondition n => !Holds(n.Inner, context),
        _ => throw new InvalidOperationException($"unknown condition {condition.GetType().Name}")
    };

    /// <summary>True when the slot's value matches any of the condition's values (before negation).</summary>
    private static bool Matches(IsCondition c, Context context)
    {
        if (!context.Pattern.Slots.TryGetValue(c.Slot, out var kind))
            throw new InvalidOperationException($"pattern '{context.Pattern.Name}' slot '{c.Slot}' has no kind; the library had errors");

        var value = context.Slot(c.Slot);
        if (value.Kind != kind)
            throw new InvalidOperationException($"pattern '{context.Pattern.Name}' slot '{c.Slot}' is a {kind} slot but was given a {value.Kind} value");

        if (kind == SlotKind.Signal)
        {
            var aspect = value.Value ?? context.UnknownSignalAs?.Invoke(c.Slot) ?? context.Book.StopAspect;
            return c.Values.Any(v => !SlotWords.Is(v, SlotWords.Unknown) && AspectNameComparer.Instance.Equals(v, aspect));
        }

        // A value outside the slot's vocabulary is treated as unknown, so it gets the restrictive reading.
        var known = kind == SlotKind.Block
            ? KnownOrNull(value.Value, SlotWords.Clear, SlotWords.Occupied)
            : KnownOrNull(value.Value, SlotWords.Normal, SlotWords.Thrown);
        return c.Values.Any(v => known == null
            ? SlotWords.Is(v, SlotWords.Unknown) || (kind == SlotKind.Block && SlotWords.Is(v, SlotWords.Occupied))
            : SlotWords.Is(v, known));
    }

    private static string? KnownOrNull(string? value, string first, string second) =>
        value == null ? null
        : SlotWords.Is(value, first) ? first
        : SlotWords.Is(value, second) ? second
        : null;
}
