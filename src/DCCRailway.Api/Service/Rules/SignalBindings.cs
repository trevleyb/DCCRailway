using DCCRailway.Service.Config;
using DCCRailway.Service.Topology;

namespace DCCRailway.Service.Rules;

/// <summary>A rule-book pattern and its slots filled from the plan (with <c>pattern</c>); empty, with <see cref="Why"/>, when nothing fits.</summary>
public sealed record SignalFit(string Pattern, IReadOnlyDictionary<string, string> Rules, string Why);

/// <summary>Fits what a signal protects (<see cref="SignalProtection"/>) to a pattern of a rule book, by the kinds and order of its slots.</summary>
public static class SignalBindings {
    /// <summary>
    /// The first pattern of <paramref name="book"/> whose slots are, for a block signal, one block and at most one signal; for a signal at a
    /// turnout, one turnout, two blocks and at most two signals; every slot of a known kind. Blocks fill in order with Next then Diverging,
    /// signals with NextSignal then DivSignal; a value not found leaves its slot out. Null when the signal protects nothing.
    /// </summary>
    public static SignalFit? Fit(SignalSystemInfo book, SignalProtection p) {
        if (p.Next is null && p.Turnout is null) return null;
        if (!book.RuleBook) return new SignalFit("", new Dictionary<string, string>(), $"'{book.Id}' is a signal system, not a rule book");

        var (turnouts, blocks, signals) = p.IsTurnout ? (1, 2, 2) : (0, 1, 1);
        foreach (var pattern in book.Patterns) {
            var slots = pattern.Slots;
            if (slots.Any(s => s.Kind is not ("block" or "turnout" or "signal"))) continue;
            if (slots.Count(s => s.Kind == "turnout") != turnouts || slots.Count(s => s.Kind == "block") != blocks || slots.Count(s => s.Kind == "signal") > signals) continue;

            var values = new Dictionary<string, Queue<string?>> {
                ["block"] = new([p.Next, p.Diverging]), ["turnout"] = new([p.Turnout]), ["signal"] = new([p.NextSignal, p.DivSignal])
            };
            var rules = new Dictionary<string, string>(StringComparer.Ordinal) { [MastConfig.PatternKey] = pattern.Name };
            foreach (var slot in slots)
                if (values[slot.Kind!].Dequeue() is { } value) rules[slot.Name] = value;
            return new SignalFit(pattern.Name, rules, "");
        }
        var wants = p.IsTurnout ? "a turnout, two blocks and two signals" : "a block and a signal";
        return new SignalFit("", new Dictionary<string, string>(), $"no pattern in '{book.Id}' takes {wants}");
    }
}
