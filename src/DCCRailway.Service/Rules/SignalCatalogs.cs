using DCCRailway.Service.Config;

namespace DCCRailway.Service.Rules;

/// <summary>
/// Builds a <see cref="SignalCatalog"/> from a config: every signal system (in config order) then every rule book (by
/// name), each with its aspects, heads and lamps, and a rule book's patterns and slots too. A book that does not load is
/// listed with the error that stopped it and empty lists. Reads only the config (and the rule-book texts it carries or
/// their files); never touches the railway.
/// </summary>
public static class SignalCatalogs {
    public static SignalCatalog Of(RailwayConfig config) {
        ArgumentNullException.ThrowIfNull(config);
        var systems = new List<SignalSystemInfo>();

        foreach (var system in config.SignalSystems) {
            var (aspects, heads) = AspectsAndHeads(system);
            systems.Add(new SignalSystemInfo(system.Id, false, aspects, heads, []));
        }

        var load = RuleLibrary.Load(config);
        foreach (var book in BookPaths(config).OrderBy(b => b.Name, StringComparer.OrdinalIgnoreCase)) {
            if (load.Library.TryGetBook(book.Name, out var resolved)) {
                var aspects = resolved.Aspects.Keys.ToList();                 // as written, in the book's order
                var (_, heads) = AspectsAndHeads(resolved.ToSignalSystem());  // heads and lamps, first-seen over the aspects
                var patterns = resolved.Patterns.Values.Select(PatternInfoOf).ToList();
                systems.Add(new SignalSystemInfo(resolved.Name, true, aspects, heads, patterns));
            } else {
                var why = load.Diagnostics
                              .FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error && string.Equals(d.At.File, book.Path, StringComparison.Ordinal))
                              ?.Message ?? "the rule book did not load";
                systems.Add(new SignalSystemInfo(book.Name, true, [], [], [], why));
            }
        }

        return new SignalCatalog(systems);
    }

    /// <summary>Each rule book's declared name and its path, for the books whose text can be read and that declare a name.</summary>
    private static IEnumerable<(string Name, string Path)> BookPaths(RailwayConfig config) {
        foreach (var path in config.RuleBooks) {
            if (TextOf(config, path) is { } text && RuleLibrary.DeclaredName(text) is { } name) yield return (name, path);
        }
    }

    /// <summary>The book's text: from <see cref="RailwayConfig.RuleBookTexts"/> if there, else from its file; null when neither can be read.</summary>
    private static string? TextOf(RailwayConfig config, string path) {
        if (config.RuleBookTexts.TryGetValue(path, out var text)) return text;
        try {
            return File.ReadAllText(Path.Combine(config.BaseDirectory ?? "", path));
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) {
            return null;
        }
    }

    /// <summary>The aspect keys in order, and the heads with their lamps in first-seen order over the aspects.</summary>
    private static (IReadOnlyList<string> Aspects, IReadOnlyList<HeadInfo> Heads) AspectsAndHeads(SignalSystemConfig system) {
        var aspects = system.Aspects.Keys.ToList();
        var order = new List<string>();                                       // head names, first-seen
        var lamps = new Dictionary<string, List<string>>(StringComparer.Ordinal);  // head → lamps, first-seen
        foreach (var heads in system.Aspects.Values) {
            foreach (var (head, headLamps) in heads) {
                if (!lamps.TryGetValue(head, out var list)) {
                    lamps[head] = list = [];
                    order.Add(head);
                }
                foreach (var lamp in headLamps.Keys) {
                    if (!list.Contains(lamp)) list.Add(lamp);
                }
            }
        }

        return (aspects, order.Select(h => new HeadInfo(h, lamps[h])).ToList());
    }

    private static PatternInfo PatternInfoOf(CompiledPattern pattern) {
        var slots = pattern.HeaderSlots
                           .Select(name => new SlotInfo(name, pattern.Slots.TryGetValue(name, out var kind) ? kind.ToString().ToLowerInvariant() : null))
                           .ToList();
        return new PatternInfo(pattern.Name, slots);
    }
}
