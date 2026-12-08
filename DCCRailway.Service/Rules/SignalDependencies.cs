using DCCRailway.Service.Config;

namespace DCCRailway.Service.Rules;

/// <summary>Which signals each signal reads through its rules' signal slots.</summary>
public static class SignalDependencies
{
    /// <summary>
    /// Every mast in the config (the first of any duplicate id) → the masts its pattern's signal slots are bound to,
    /// in slot order, without repeats. A mast without rules, or whose book, pattern or binding doesn't resolve, reads none.
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Build(RailwayConfig c, RuleLibrary library)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(library);
        var mastIds = c.Signals.Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        var result = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var mast in c.Signals)
        {
            if (result.ContainsKey(mast.Id)) continue;
            var reads = new List<string>();
            if (PatternOf(mast, library) is { } pattern)
                foreach (var (slot, kind) in pattern.Slots)
                    if (kind == SlotKind.Signal && mast.Rules!.TryGetValue(slot, out var bound) && mastIds.Contains(bound) && !reads.Contains(bound))
                        reads.Add(bound);
            result[mast.Id] = reads;
        }

        return result;
    }

    /// <summary>The rule book a mast's <c>system</c> names (exact name, as signal system ids are matched), or null.</summary>
    public static ResolvedBook? BookOf(MastConfig mast, RuleLibrary library) =>
        library.TryGetBook(mast.System, out var book) && string.Equals(book.Name, mast.System, StringComparison.Ordinal) ? book : null;

    /// <summary>The pattern a mast's rules name in its book, or null when it has no rules or they don't resolve.</summary>
    public static CompiledPattern? PatternOf(MastConfig mast, RuleLibrary library) =>
        mast.Rules is { } rules && rules.TryGetValue(MastConfig.PatternKey, out var name) && BookOf(mast, library) is { } book
        && book.Patterns.TryGetValue(name, out var pattern)
            ? pattern
            : null;
}
