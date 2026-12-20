using DCCRailway.Service.Config;
using DCCRailway.Service.Topology;

namespace DCCRailway.Service.Rules;

/// <summary>
/// A rule-book pattern and its slots filled from the plan (with <c>pattern</c>); empty, with <see cref="Why"/>, when nothing fits.
/// <see cref="Missing"/>: slots neither the plan nor the current rules fill. <see cref="ByOrder"/>: some slot was filled by its
/// place among slots of its kind, not by its name, so it is worth checking.
/// </summary>
public sealed record SignalFit(string Pattern, IReadOnlyDictionary<string, string> Rules, string Why) {
    public IReadOnlyList<string> Missing { get; init; } = [];
    public bool ByOrder { get; init; }
}

/// <summary>Fits what a signal protects (<see cref="SignalProtection"/>) to a pattern of a rule book, by the names, kinds and order of its slots.</summary>
public static class SignalBindings {
    /// <summary>
    /// The pattern of <paramref name="book"/> whose slots are, for a block signal, one block and at most one signal; for a signal at a
    /// turnout, one turnout, two blocks and at most two signals; every slot of a known kind. Of those, the signal's current pattern,
    /// else the one with the most slots (the first of equals). A slot named next, diverging, turnout, nextSignal or divSignal takes that
    /// value; the rest take the values left, of their kind, in order (blocks Next then Diverging, signals NextSignal then DivSignal).
    /// A slot the plan cannot fill keeps its value in <paramref name="current"/>, else is <see cref="SignalFit.Missing"/>.
    /// Null when the signal protects nothing.
    /// </summary>
    public static SignalFit? Fit(SignalSystemInfo book, SignalProtection p, IReadOnlyDictionary<string, string>? current = null) {
        if (p.Next is null && p.Turnout is null) return null;
        if (!book.RuleBook) return new SignalFit("", new Dictionary<string, string>(), $"'{book.Id}' is a signal system, not a rule book");

        var (turnouts, blocks, signals) = p.IsTurnout ? (1, 2, 2) : (0, 1, 1);
        var fitting = book.Patterns.Where(pattern => pattern.Slots.All(s => s.Kind is "block" or "turnout" or "signal")
                                                     && pattern.Slots.Count(s => s.Kind == "turnout") == turnouts
                                                     && pattern.Slots.Count(s => s.Kind == "block") == blocks
                                                     && pattern.Slots.Count(s => s.Kind == "signal") <= signals).ToList();
        var now = current?.GetValueOrDefault(MastConfig.PatternKey);
        var chosen = fitting.FirstOrDefault(x => x.Name == now) ?? fitting.OrderByDescending(x => x.Slots.Count).FirstOrDefault();
        if (chosen is null) {
            var wants = p.IsTurnout ? "a turnout, two blocks and two signals" : "a block and a signal";
            return new SignalFit("", new Dictionary<string, string>(), $"no pattern in '{book.Id}' takes {wants}");
        }

        var roles = new List<(string Name, string Kind, string? Value)> {
            ("next", "block", p.Next), ("diverging", "block", p.Diverging), ("turnout", "turnout", p.Turnout),
            ("nextSignal", "signal", p.NextSignal), ("divSignal", "signal", p.DivSignal)
        };
        if (!p.IsTurnout) roles.RemoveAll(r => r.Name is "diverging" or "turnout" or "divSignal");
        var left = roles.ToList();
        var byName = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var slot in chosen.Slots) {
            var match = left.FindIndex(r => string.Equals(r.Name, slot.Name, StringComparison.OrdinalIgnoreCase) && r.Kind == slot.Kind);
            if (match < 0) continue;
            byName[slot.Name] = left[match].Value;
            left.RemoveAt(match);
        }
        var rules = new Dictionary<string, string>(StringComparer.Ordinal) { [MastConfig.PatternKey] = chosen.Name };
        var missing = new List<string>();
        var byOrder = false;
        foreach (var slot in chosen.Slots) {
            string? value;
            if (byName.TryGetValue(slot.Name, out var named)) value = named;
            else {
                var next = left.FindIndex(r => r.Kind == slot.Kind);
                value = next < 0 ? null : left[next].Value;
                if (next >= 0) left.RemoveAt(next);
                byOrder = true;
            }
            value ??= current?.GetValueOrDefault(slot.Name);
            if (value is null) missing.Add(slot.Name);
            else rules[slot.Name] = value;
        }
        return new SignalFit(chosen.Name, rules, "") { Missing = missing, ByOrder = byOrder };
    }
}
