using DCCRailway.Service.Config;

namespace DCCRailway.Web.Editing;

/// <summary>
/// A signal system being edited, as a grid: heads, each with its lamps in order, and aspects in order, each giving every lamp a
/// state (<c>on</c>, <c>off</c> or <c>flash</c>). A state is held against the head and the lamp's place, so renaming a head or a
/// lamp keeps every aspect's setting. <see cref="ToConfig"/> writes every lamp of every head in every aspect, <c>off</c> included.
/// </summary>
public sealed class SystemGrid {
    public const string On = "on", Off = "off", Flash = "flash";

    public sealed class Head {
        public string Name { get; set; } = "";
        public List<string> Lamps { get; init; } = [];
    }

    public sealed class Aspect {
        public string Name { get; set; } = "";
        internal Dictionary<Head, List<string>> States { get; } = [];
    }

    public string Id { get; set; } = "";
    public string? Note { get; set; }
    public List<Head> Heads { get; } = [];
    public List<Aspect> Aspects { get; } = [];

    /// <summary>A saved system's grid: heads and lamps in the order first seen over the aspects; a lamp an aspect does not name is off.</summary>
    public static SystemGrid From(SignalSystemConfig c) {
        var g = new SystemGrid { Id = c.Id, Note = c.Note };
        foreach (var heads in c.Aspects.Values)
            foreach (var (name, lamps) in heads) {
                var head = g.Heads.FirstOrDefault(h => h.Name == name);
                if (head is null) g.Heads.Add(head = new Head { Name = name });
                foreach (var lamp in lamps.Keys) if (!head.Lamps.Contains(lamp)) head.Lamps.Add(lamp);
            }
        foreach (var (name, heads) in c.Aspects) {
            var aspect = new Aspect { Name = name };
            g.Aspects.Add(aspect);
            foreach (var head in g.Heads)
                aspect.States[head] = [.. head.Lamps.Select(l => heads.GetValueOrDefault(head.Name)?.GetValueOrDefault(l) is { } s ? Normal(s) : Off)];
        }
        return g;
    }

    /// <summary>The state of <paramref name="lamp"/> of <paramref name="head"/> in <paramref name="aspect"/>; off when not set.</summary>
    public string State(Aspect aspect, string head, string lamp) {
        var h = Heads.FirstOrDefault(x => x.Name == head);
        var i = h?.Lamps.IndexOf(lamp) ?? -1;
        return h is not null && i >= 0 && aspect.States.TryGetValue(h, out var states) && i < states.Count ? states[i] : Off;
    }

    public string State(Aspect aspect, Head head, int lamp) =>
        aspect.States.TryGetValue(head, out var states) && lamp < states.Count ? states[lamp] : Off;

    public void Set(Aspect aspect, string head, string lamp, string state) {
        var h = Heads.First(x => x.Name == head);
        Set(aspect, h, h.Lamps.IndexOf(lamp), state);
    }

    public void Set(Aspect aspect, Head head, int lamp, string state) {
        if (!aspect.States.TryGetValue(head, out var states)) aspect.States[head] = states = [];
        while (states.Count <= lamp) states.Add(Off);
        states[lamp] = state;
    }

    public void RenameHead(Head head, string name) => head.Name = name;

    public void RenameLamp(Head head, int lamp, string name) => head.Lamps[lamp] = name;

    public void RemoveHead(Head head) {
        Heads.Remove(head);
        foreach (var a in Aspects) a.States.Remove(head);
    }

    public void RemoveLamp(Head head, int lamp) {
        head.Lamps.RemoveAt(lamp);
        foreach (var a in Aspects)
            if (a.States.TryGetValue(head, out var states) && lamp < states.Count) states.RemoveAt(lamp);
    }

    public SignalSystemConfig ToConfig() {
        var aspects = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>>(StringComparer.Ordinal);
        foreach (var aspect in Aspects) {
            var heads = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
            foreach (var head in Heads) {
                var lamps = new Dictionary<string, string>(StringComparer.Ordinal);
                for (var i = 0; i < head.Lamps.Count; i++) lamps.TryAdd(head.Lamps[i].Trim(), State(aspect, head, i));
                heads.TryAdd(head.Name.Trim(), lamps);
            }
            aspects.TryAdd(aspect.Name.Trim(), heads);
        }
        return new SignalSystemConfig(Id.Trim(), aspects) { Note = string.IsNullOrWhiteSpace(Note) ? null : Note.Trim() };
    }

    /// <summary>The first blank or repeated name, in words; null when every name is fine.</summary>
    public string? Problem() {
        if (string.IsNullOrWhiteSpace(Id)) return "the signal system has no id";
        if (Aspects.Any(a => string.IsNullOrWhiteSpace(a.Name))) return "an aspect has no name";
        if (Aspects.Select(a => a.Name.Trim()).GroupBy(AspectKey).FirstOrDefault(g => g.Count() > 1) is { } aspect) return $"two aspects are called {aspect.First()}";
        if (Aspects.Count == 0 && Heads.Count > 0) return "add an aspect: a signal system keeps its heads and lamps only in its aspects";
        if (Heads.Any(h => string.IsNullOrWhiteSpace(h.Name))) return "a head has no name";
        if (Repeated(Heads.Select(h => h.Name)) is { } head) return $"two heads are called {head}";
        foreach (var h in Heads) {
            if (h.Lamps.Any(string.IsNullOrWhiteSpace)) return $"head {h.Name.Trim()} has a lamp with no colour";
            if (Repeated(h.Lamps) is { } lamp) return $"head {h.Name.Trim()} has two lamps called {lamp}";
        }
        return null;
    }

    private static string? Repeated(IEnumerable<string> names) =>
        names.Select(n => n.Trim()).GroupBy(n => n, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1)?.Key;

    /// <summary>An aspect name as the server compares it: any case, with leading, trailing and repeated inner whitespace ignored.</summary>
    private static string AspectKey(string name) => string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();

    private static string Normal(string state) => state.Trim().ToLowerInvariant() switch {
        "on" => On, "flash" or "flashing" => Flash, _ => Off
    };
}
