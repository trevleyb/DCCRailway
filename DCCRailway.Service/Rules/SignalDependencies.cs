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

    /// <summary>
    /// Every loop in <paramref name="dependencies"/> (as <see cref="Build"/> returns), once each: its masts in reading
    /// order, starting from the smallest id and ending with it again (<c>A -> B -> A</c>; a mast that reads itself is
    /// <c>A -> A</c>). In the order they are found.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<string>> Loops(IReadOnlyDictionary<string, IReadOnlyList<string>> dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        var loops = new List<IReadOnlyList<string>>();
        var found = new HashSet<string>(StringComparer.Ordinal);
        var done = new HashSet<string>(StringComparer.Ordinal);
        var path = new List<string>();

        void Visit(string mast)
        {
            var at = path.IndexOf(mast);
            if (at >= 0)
            {
                // Name the loop from its smallest id, so it is found once whichever mast reached it.
                var loop = path.Skip(at).ToList();
                var start = loop.IndexOf(loop.Min(StringComparer.Ordinal)!);
                var names = loop.Skip(start).Concat(loop.Take(start)).ToList();
                names.Add(names[0]);
                if (found.Add(string.Join("\u0001", names))) loops.Add(names);
                return;
            }

            if (done.Contains(mast)) return;
            path.Add(mast);
            foreach (var next in dependencies.GetValueOrDefault(mast) ?? []) Visit(next);
            path.RemoveAt(path.Count - 1);
            done.Add(mast);
        }

        foreach (var mast in dependencies.Keys) Visit(mast);
        return loops;
    }

    /// <summary>The slots of <paramref name="pattern"/>'s header that <paramref name="mast"/>'s rules don't bind, in header order, without repeats.</summary>
    public static IReadOnlyList<string> UnboundSlots(MastConfig mast, CompiledPattern pattern)
    {
        ArgumentNullException.ThrowIfNull(mast);
        ArgumentNullException.ThrowIfNull(pattern);
        return pattern.HeaderSlots.Distinct(StringComparer.Ordinal).Where(slot => mast.Rules?.ContainsKey(slot) != true).ToList();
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
