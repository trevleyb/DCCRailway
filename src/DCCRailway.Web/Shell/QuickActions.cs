using DCCRailway.Service.Config;
using DCCRailway.Web.State;

namespace DCCRailway.Web.Shell;

/// <summary>What the quick-actions bar can do with what it finds.</summary>
public enum QuickVerb { Open, Drive, Close, Throw, Set, On, Off }

/// <summary>One thing to do with a result, and the words on its button (a turnout's and a light's in the style's words).</summary>
public sealed record QuickAction(QuickVerb Verb, string Text);

/// <summary>One thing the bar found: its section, its kind ("loco", "turnout", …, "section"), id, words and where Open goes,
/// and what can be done with it; the first action is the one Enter does.</summary>
public sealed record QuickResult(Section Section, string Kind, string Id, string Text, string Href, IReadOnlyList<QuickAction> Actions) {
    public QuickAction Default => Actions[0];
}

/// <summary>
/// The quick-actions bar's finder (R6; spec: heading bar and search box; prototype §6): the typed words against the layout's
/// locos, turnouts, routes, lights, blocks, sensors, signals and turntables, and the sections. A first word that is a verb
/// (drive, open, set, throw, close, on, off, or the style's own words for a turnout's and a light's two states, "reverse"
/// when the style says Normal / Reverse) moves that action first for the items that can do it; with no verb Open is first,
/// so Enter never moves anything on the layout unless an action was asked for. A verb alone lists what it can act on.
/// Ranked: exact id, then id starting with the words, then id or name containing them; sections last within a rank's ties
/// by their order; at most <c>max</c>.
/// </summary>
public static class QuickActions {
    public static IReadOnlyList<QuickResult> Find(string typed, RailwayConfig? config, StateWords words, int max = 8) {
        ArgumentNullException.ThrowIfNull(words);
        var text = (typed ?? "").Trim();
        if (text.Length == 0) return [];
        var all = Items(config, words).Concat(SectionResults()).ToList();
        var (verb, rest) = Split(text, words);
        if (verb is not null && rest.Length > 0 && all.Any(r => Rank(r, text) > 0)) (verb, rest) = (null, text); // a name that starts with a verb is a name
        IEnumerable<(QuickResult R, int Rank)> ranked = rest.Length == 0 && verb is not null
            ? all.Where(r => r.Actions.Any(a => a.Verb == verb)).Select(r => (r, 3))                             // a verb alone: what it acts on,
                 .Concat(all.Where(r => r.Actions.All(a => a.Verb != verb)).Select(r => (r, Rank(r, text))).Where(x => x.Item2 > 0)) // then the word's matches ("set": Settings)
            : all.Select(r => (r, Rank(r, rest))).Where(x => x.Item2 > 0);
        return ranked.OrderByDescending(x => x.Rank)
                     .Take(max)
                     .Select(x => verb is { } v && rest.Length > 0 && x.R.Actions.FirstOrDefault(a => a.Verb == v) is { } asked // a verb alone names no item: Enter only opens
                                      ? x.R with { Actions = [asked, .. x.R.Actions.Where(a => a != asked)] }
                                      : x.R)
                     .ToList();
    }

    /// <summary>The verb the first word names (null when none) and the words after it; a lone word that is not a plain verb is
    /// the rest.</summary>
    private static (QuickVerb? Verb, string Words) Split(string text, StateWords words) {
        var space = text.IndexOf(' ');
        var first = (space < 0 ? text : text[..space]).ToLowerInvariant();
        var rest = space < 0 ? "" : text[(space + 1)..].Trim();
        var verb = first switch {
            "open" => QuickVerb.Open, "drive" => QuickVerb.Drive, "set" => QuickVerb.Set, "throw" => QuickVerb.Throw,
            "close" => QuickVerb.Close, "on" => QuickVerb.On, "off" => QuickVerb.Off, _ => (QuickVerb?)null
        };
        if (verb is null && rest.Length > 0) verb = Word(first, words); // a style's word alone ("main") is searched for
        return verb is null ? (null, text) : (verb, rest);
    }

    private static QuickVerb? Word(string word, StateWords words) {
        if (word == Lower(words.Turnout(DCCRailway.Common.Types.DCCTurnoutState.Closed))) return QuickVerb.Close;
        if (word == Lower(words.Turnout(DCCRailway.Common.Types.DCCTurnoutState.Thrown))) return QuickVerb.Throw;
        if (word == Lower(words.Light(true))) return QuickVerb.On;
        if (word == Lower(words.Light(false))) return QuickVerb.Off;
        return null;
    }

    private static string Lower(string s) => s.ToLowerInvariant();

    private static int Rank(QuickResult r, string words) {
        if (r.Id.Equals(words, StringComparison.OrdinalIgnoreCase)) return 3;
        if (r.Id.StartsWith(words, StringComparison.OrdinalIgnoreCase)) return 2;
        return r.Text.Contains(words, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
    }

    private static IEnumerable<QuickResult> Items(RailwayConfig? c, StateWords w) {
        if (c is null) yield break;
        QuickAction open = new(QuickVerb.Open, "Open");
        QuickAction closed = new(QuickVerb.Close, w.Turnout(DCCRailway.Common.Types.DCCTurnoutState.Closed)),
                    thrown = new(QuickVerb.Throw, w.Turnout(DCCRailway.Common.Types.DCCTurnoutState.Thrown));
        QuickAction lit = new(QuickVerb.On, w.Light(true)), dark = new(QuickVerb.Off, w.Light(false));
        foreach (var l in c.Locos) yield return new(Section.Roster, "loco", l.Id, Text(l.Id, l.Name), "/roster?item=" + Esc(l.Id), [open, new(QuickVerb.Drive, "Drive")]);
        foreach (var t in c.Turnouts) yield return new(Section.Accessories, "turnout", t.Id, Text(t.Id, t.Name), Acc("turnouts", t.Id), [open, closed, thrown]);
        foreach (var r in c.Routes) yield return new(Section.Routes, "route", r.Id, Text(r.Id, r.Name), "/routes?item=" + Esc(r.Id), [open, new(QuickVerb.Set, "Set")]);
        foreach (var l in c.Lights) yield return new(Section.Accessories, "light", l.Id, Text(l.Id, l.Name), Acc("lights", l.Id), [open, lit, dark]);
        foreach (var b in c.Blocks) yield return new(Section.Accessories, "block", b.Id, Text(b.Id, b.Name), Acc("blocks", b.Id), [open]);
        foreach (var s in c.Sensors) yield return new(Section.Accessories, "sensor", s.Id, Text(s.Id, s.Name), Acc("sensors", s.Id), [open]);
        foreach (var s in c.Signals) yield return new(Section.Accessories, "signal", s.Id, Text(s.Id, s.Name), Acc("signals", s.Id), [open]);
        foreach (var t in c.Turntables) yield return new(Section.Accessories, "turntable", t.Id, Text(t.Id, t.Name), Acc("turntables", t.Id), [open]);
    }

    private static IEnumerable<QuickResult> SectionResults() =>
        Sections.All.Select(s => new QuickResult(s.Section, "section", s.Text, s.Text, s.Href, [new(QuickVerb.Open, "Open")]));

    private static string Text(string id, string? name) => string.IsNullOrWhiteSpace(name) || name == id ? id : $"{id} · {name}";

    private static string Acc(string kind, string id) => $"/accessories/{kind}?item={Esc(id)}";

    private static string Esc(string id) => Uri.EscapeDataString(id);
}
