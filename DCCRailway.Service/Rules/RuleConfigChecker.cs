using DCCRailway.Service.Config;
using DCCRailway.Service.Signals;

namespace DCCRailway.Service.Rules;

/// <summary>
/// Checks rule books and the masts that use them: everything about signal rules that can be found before the layout
/// runs. Rule-book diagnostics (and the per-pattern findings below) print as <c>file:line:col: error|warning: message</c>,
/// sorted by file, line and column; findings about a mast name the mast.
/// </summary>
/// <remarks>
/// When the library loaded with errors, the checks that run patterns (reachable aspects and the heads that show
/// them, unreachable rules, uncovered cases) are skipped: such patterns are never evaluated.
/// </remarks>
public static class RuleConfigChecker
{
    public static (IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings) Check(RailwayConfig c, RuleLibraryLoad load)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(load);
        var run = new Run(c, load);
        run.CheckAll();
        return (run.Errors, run.Warnings);
    }

    private sealed class Run
    {
        private readonly RailwayConfig _c;
        private readonly RuleLibrary _library;
        private readonly bool _libraryHasErrors;
        private readonly List<Diagnostic> _diagnostics;
        private readonly List<string> _errors = [];
        private readonly List<string> _warnings = [];
        private readonly HashSet<string> _blocks;
        private readonly Dictionary<string, TurnoutConfig> _turnouts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, MastConfig> _masts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, SignalSystemConfig> _systems = new(StringComparer.Ordinal);
        private readonly Dictionary<string, RuleTableResult> _tables = new(StringComparer.Ordinal);
        private readonly HashSet<(string Book, string Pattern)> _patternsReported = [];
        private readonly List<string> _turnoutsWithoutFeedback = [];

        public Run(RailwayConfig c, RuleLibraryLoad load)
        {
            _c = c;
            _library = load.Library;
            _diagnostics = [.. load.Diagnostics];
            _libraryHasErrors = load.Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);
            _blocks = c.Blocks.Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var t in c.Turnouts) _turnouts.TryAdd(t.Id, t);
            foreach (var m in c.Signals) _masts.TryAdd(m.Id, m);
            foreach (var s in c.SignalSystems) _systems.TryAdd(s.Id, s);
        }

        public List<string> Errors { get; } = [];
        public List<string> Warnings { get; } = [];

        public void CheckAll()
        {
            foreach (var system in _systems.Values)
                if (_library.TryGetBook(system.Id, out var book))
                    _errors.Add($"signal system '{system.Id}' has the same id as rule book '{book.Name}'");

            var patterns = _library.Books.SelectMany(b => b.Patterns.Values).Distinct(ReferenceEqualityComparer.Instance).Cast<CompiledPattern>();
            foreach (var pattern in patterns) CheckTurnoutSafety(pattern);

            foreach (var mast in _c.Signals) CheckMast(mast);
            CheckLoops();

            foreach (var id in _turnoutsWithoutFeedback)
                _warnings.Add($"turnout '{id}' is bound to signal rules but has no feedback: throws from handhelds or local buttons won't be seen");

            var sorted = _diagnostics.OrderBy(d => d.At.File, StringComparer.Ordinal).ThenBy(d => d.At.Line).ThenBy(d => d.At.Column).ToList();
            Errors.AddRange(sorted.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()));
            Warnings.AddRange(sorted.Where(d => d.Severity == DiagnosticSeverity.Warning).Select(d => d.ToString()));
            Errors.AddRange(_errors);
            Warnings.AddRange(_warnings);
        }

        // ---------------------------------------------------------------- masts

        private void CheckMast(MastConfig mast)
        {
            foreach (var head in mast.Heads)
                if (head.Style != null && !head.IsSearchlight)
                    _errors.Add($"signal '{mast.Id}' head '{head.Name}': style must be {HeadConfig.Searchlight}, got '{head.Style}'");

            // A signal system wins over a book of the same id, as in SignalMastController (the clash is reported above).
            if (_systems.TryGetValue(mast.System, out var system))
            {
                if (mast.Rules != null) _errors.Add($"signal '{mast.Id}': rules need a rule-book system, but '{mast.System}' is a signal system");
                CheckSignalSystemLamps(mast, system);
                return;
            }

            var book = SignalDependencies.BookOf(mast, _library);
            if (book == null)
            {
                var hint = _library.TryGetBook(mast.System, out var near) ? $" (rule book names must match exactly: '{near.Name}')" : "";
                _errors.Add($"signal '{mast.Id}': unknown system '{mast.System}'{hint}");
                return;
            }

            var reachable = mast.Rules == null ? book.Aspects.Values.Select(a => a.Name).ToList() : CheckRules(mast, book);
            if (reachable != null) CheckHeads(mast, book, reachable);
        }

        /// <summary>Checks the binding; returns the aspects the mast can show, or null when they can't be worked out.</summary>
        private IReadOnlyCollection<string>? CheckRules(MastConfig mast, ResolvedBook book)
        {
            var rules = mast.Rules!;
            if (!rules.TryGetValue(MastConfig.PatternKey, out var name))
            {
                _errors.Add($"signal '{mast.Id}': rules have no '{MastConfig.PatternKey}'");
                return null;
            }

            if (!book.Patterns.TryGetValue(name, out var pattern))
            {
                _errors.Add($"signal '{mast.Id}': pattern '{name}' is not in book '{book.Name}'");
                return null;
            }

            var header = pattern.HeaderSlots.Distinct(StringComparer.Ordinal).ToList();
            foreach (var key in rules.Keys)
                if (key != MastConfig.PatternKey && !header.Contains(key, StringComparer.Ordinal))
                    _errors.Add($"signal '{mast.Id}': '{key}' is not a slot of pattern '{pattern.Name}' (slots: {string.Join(", ", header)})");

            var bound = true;
            var signalBooks = new Dictionary<string, (string Mast, ResolvedBook Book)>(StringComparer.Ordinal);
            foreach (var slot in header)
            {
                if (!rules.TryGetValue(slot, out var id))
                {
                    _errors.Add($"signal '{mast.Id}': slot '{slot}' of pattern '{pattern.Name}' is not bound");
                    bound = false;
                    continue;
                }

                if (!pattern.Slots.TryGetValue(slot, out var kind))
                {
                    // An undeclared slot no rule uses has no kind: any entity will do.
                    if (!_blocks.Contains(id) && !_turnouts.ContainsKey(id) && !_masts.ContainsKey(id))
                    {
                        _errors.Add($"signal '{mast.Id}': slot '{slot}' is bound to '{id}', which is not a block, turnout or signal id");
                        bound = false;
                    }

                    continue;
                }

                bound &= CheckSlot(mast, slot, kind, id, signalBooks);
            }

            CheckSignalSlotAspects(mast, pattern, signalBooks);
            if (!bound || _libraryHasErrors) return null;
            return Reachable(pattern, book, signalBooks);
        }

        private bool CheckSlot(MastConfig mast, string slot, SlotKind kind, string id, Dictionary<string, (string Mast, ResolvedBook Book)> signalBooks)
        {
            switch (kind)
            {
                case SlotKind.Block when _blocks.Contains(id):
                    return true;
                case SlotKind.Turnout when _turnouts.TryGetValue(id, out var turnout):
                    if (turnout.Feedback == null && !_turnoutsWithoutFeedback.Contains(id)) _turnoutsWithoutFeedback.Add(id);
                    return true;
                case SlotKind.Signal when _masts.TryGetValue(id, out var other):
                    if (!_systems.ContainsKey(other.System) && SignalDependencies.BookOf(other, _library) is { } otherBook)
                    {
                        signalBooks[slot] = (other.Id, otherBook);
                        return true;
                    }

                    // An unknown system is reported on that mast itself.
                    if (_systems.ContainsKey(other.System))
                        _errors.Add($"signal '{mast.Id}': slot '{slot}' is bound to signal '{other.Id}', whose system '{other.System}' is not a rule book");
                    return false;
                default:
                    var kindName = kind.ToString().ToLowerInvariant();
                    _errors.Add($"signal '{mast.Id}': slot '{slot}' is a {kindName} slot, but '{id}' is not a {kindName} id");
                    return false;
            }
        }

        /// <summary>Every aspect a condition names on a signal slot must be in the bound signal's book.</summary>
        private void CheckSignalSlotAspects(MastConfig mast, CompiledPattern pattern, Dictionary<string, (string Mast, ResolvedBook Book)> signalBooks)
        {
            var reported = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (test, _) in Tests(pattern.Body))
            {
                if (!signalBooks.TryGetValue(test.Slot, out var target)) continue;
                foreach (var value in test.Values)
                {
                    if (SlotWords.Is(value, SlotWords.Unknown) || target.Book.CanonicalAspect(value) != null) continue;
                    var message = $"signal '{mast.Id}': pattern '{pattern.Name}' tests slot '{test.Slot}' for '{value.Trim()}' (line {test.Span.Line}), " +
                                  $"but signal '{target.Mast}' uses book '{target.Book.Name}', which has no such aspect";
                    if (reported.Add(message)) _errors.Add(message);
                }
            }
        }

        /// <summary>
        /// The aspects the generated table reaches, plus the book's stop aspect (always: the engine's fail-safe paths
        /// send it); every aspect when the table is too large. Reports the table's findings once per pattern.
        /// </summary>
        private IReadOnlyCollection<string> Reachable(CompiledPattern pattern, ResolvedBook book, Dictionary<string, (string Mast, ResolvedBook Book)> signalBooks)
        {
            // The table depends only on the pattern, the mast's book and the books of the signals it reads.
            var key = string.Join("\u0001", new[] { pattern.Book, pattern.Name, book.Name }
                .Concat(pattern.Slots.Keys.Where(signalBooks.ContainsKey).Select(s => $"{s}={signalBooks[s].Book.Name}")));
            if (!_tables.TryGetValue(key, out var table))
            {
                table = RuleTable.Build(pattern, book,
                    slot => signalBooks[slot].Book.Aspects.Values.Select(a => a.Name).ToList(),
                    slot => signalBooks[slot].Book.StopAspect);
                _tables[key] = table;
            }

            if (_patternsReported.Add((pattern.Book, pattern.Name))) ReportTable(pattern, book, table);

            if (table.TooLarge) return book.Aspects.Values.Select(a => a.Name).ToList();
            var reachable = new HashSet<string>(table.Rows.Select(r => r.Aspect), AspectNameComparer.Instance);
            // The engine's fail-safe paths send stop, so every bound mast must be able to show it.
            reachable.Add(book.StopAspect);
            return reachable;
        }

        private void ReportTable(CompiledPattern pattern, ResolvedBook book, RuleTableResult table)
        {
            if (table.TooLarge)
            {
                Warn(pattern.Span, $"pattern '{pattern.Name}': too many combinations to check (more than {RuleTable.MaxCombinations}); " +
                                   "its reachable aspects, unreachable rules and uncovered cases were not checked");
                return;
            }

            foreach (var rule in table.Unreachable)
                Warn(rule, $"pattern '{pattern.Name}': this rule can never fire: an earlier rule always matches first");

            if (table.Uncovered.Count > 0)
            {
                var cases = table.Uncovered.Select(row =>
                {
                    var cells = row.Cells.Select((cell, i) => (Column: table.Columns[i], Cell: cell)).Where(x => x.Cell != "-").ToList();
                    return cells.Count == 0 ? "every case" : string.Join(", ", cells.Select(x => $"{x.Column}={x.Cell}"));
                });
                Warn(pattern.Span, $"pattern '{pattern.Name}': some cases match no rule and show {table.Uncovered[0].Aspect}: {string.Join("; ", cases)}");
            }
        }

        // ---------------------------------------------------------------- heads

        private void CheckHeads(MastConfig mast, ResolvedBook book, IReadOnlyCollection<string> reachable)
        {
            var wanted = new HashSet<string>(reachable, AspectNameComparer.Instance);
            foreach (var aspect in book.Aspects.Values.Where(a => wanted.Contains(a.Name)))
            {
                foreach (var head in aspect.Heads.Select(h => h.Head).Distinct(StringComparer.OrdinalIgnoreCase))
                    if (!mast.Heads.Any(h => string.Equals(h.Name, head, StringComparison.OrdinalIgnoreCase)))
                        _errors.Add($"signal '{mast.Id}': aspect '{aspect.Name}' uses head '{head}', which the mast doesn't have");

                foreach (var head in mast.Heads)
                {
                    if (IsDriver(head, ConfigValidator.AspectDecoder))
                    {
                        if (head.Aspects == null || !head.Aspects.Keys.Any(k => AspectNameComparer.Instance.Equals(k, aspect.Name)))
                            _errors.Add($"signal '{mast.Id}' head '{head.Name}': no mapping for aspect '{aspect.Name}'");
                    }
                    else if (IsDriver(head, ConfigValidator.LampOutputs))
                    {
                        var lit = aspect.Heads.Where(h => string.Equals(h.Head, head.Name, StringComparison.OrdinalIgnoreCase))
                            .SelectMany(h => h.Lamps).Select(l => l.Colour).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                        if (lit.Any(lamp => head.Lamps == null || !head.Lamps.Keys.Any(k => string.Equals(k, lamp, StringComparison.OrdinalIgnoreCase))))
                            _errors.Add($"signal '{mast.Id}' head '{head.Name}': no mapping for aspect '{aspect.Name}'");
                        CheckLitLamps(mast, head, aspect.Name, lit);
                    }
                }
            }
        }

        /// <summary>A signal-system mast can show every aspect of its system; its mappings are checked by <see cref="ConfigValidator"/>.</summary>
        private void CheckSignalSystemLamps(MastConfig mast, SignalSystemConfig system)
        {
            foreach (var (aspect, heads) in system.Aspects)
            foreach (var head in mast.Heads.Where(h => IsDriver(h, ConfigValidator.LampOutputs)))
            {
                var lit = heads.Where(h => string.Equals(h.Key, head.Name, StringComparison.OrdinalIgnoreCase))
                    .SelectMany(h => h.Value).Where(l => SignalMastController.ParseLamp(l.Value) is LampState.On or LampState.Flash)
                    .Select(l => l.Key).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                CheckLitLamps(mast, head, aspect, lit);
            }
        }

        private void CheckLitLamps(MastConfig mast, HeadConfig head, string aspect, IReadOnlyList<string> lit)
        {
            if (lit.Count < 2) return;
            if (head.IsSearchlight)
                _errors.Add($"signal '{mast.Id}' head '{head.Name}': a searchlight shows one colour, but aspect '{aspect}' lights {And(lit)}");
            else
                _warnings.Add($"signal '{mast.Id}' head '{head.Name}': aspect '{aspect}' lights two colours on one head ({And(lit)})");
        }

        private static bool IsDriver(HeadConfig head, string driver) => string.Equals(head.Driver, driver, StringComparison.OrdinalIgnoreCase);

        private static string And(IReadOnlyList<string> items) =>
            items.Count == 1 ? items[0] : $"{string.Join(", ", items.Take(items.Count - 1))} and {items[^1]}";

        // ---------------------------------------------------------------- loops

        private void CheckLoops()
        {
            var deps = SignalDependencies.Build(_c, _library);
            var done = new HashSet<string>(StringComparer.Ordinal);
            var reported = new HashSet<string>(StringComparer.Ordinal);
            var path = new List<string>();

            void Visit(string mast)
            {
                var at = path.IndexOf(mast);
                if (at >= 0)
                {
                    // Name the loop from its smallest id, so it is reported once whichever mast found it.
                    var loop = path.Skip(at).ToList();
                    var start = loop.IndexOf(loop.Min(StringComparer.Ordinal)!);
                    var names = loop.Skip(start).Concat(loop.Take(start)).ToList();
                    names.Add(names[0]);
                    var message = $"signals depend on each other in a loop: {string.Join(" -> ", names)}";
                    if (reported.Add(message)) _errors.Add(message);
                    return;
                }

                if (done.Contains(mast)) return;
                path.Add(mast);
                foreach (var next in deps.GetValueOrDefault(mast) ?? []) Visit(next);
                path.RemoveAt(path.Count - 1);
                done.Add(mast);
            }

            foreach (var mast in deps.Keys) Visit(mast);
        }

        // ---------------------------------------------------------------- turnout safety

        /// <summary>
        /// An unknown turnout matches neither <c>is normal</c> nor <c>is thrown</c>, so it falls through to later rules,
        /// and a negated test (<c>is not normal</c>, <c>!thrown</c>, <c>not t is normal</c>) matches it. A pattern should
        /// guard each turnout with a top-level rule or group whose condition is <c>t is unknown</c>, alone or or-ed with
        /// other conditions: one and-ed with more, or nested in another group, guards only part of the cases, so it
        /// doesn't count. A group counts only when its own body ends the matter with an <c>otherwise</c>. Negated tests before the guard are reported; those in the guard's own condition are not.
        /// </summary>
        private void CheckTurnoutSafety(CompiledPattern pattern)
        {
            foreach (var (slot, kind) in pattern.Slots)
            {
                if (kind != SlotKind.Turnout) continue;
                var negatedFirst = new List<IsCondition>();
                var guarded = false;
                foreach (var node in pattern.Body)
                {
                    var condition = node switch { WhenRule r => r.When, WhenGroup g when AlwaysDecides(g) => g.When, _ => null };
                    if (condition != null && IsUnknownGuard(condition, slot))
                    {
                        guarded = true;
                        break;
                    }

                    negatedFirst.AddRange(Tests([node])
                        .Where(t => t.Test.Slot == slot && t.Negated && !t.Test.Values.Any(v => SlotWords.Is(v, SlotWords.Unknown)))
                        .Select(t => t.Test));
                }

                if (!guarded)
                    Warn(pattern.Span, $"pattern '{pattern.Name}': turnout slot '{slot}' has no top-level `is unknown` rule: an unknown turnout " +
                                       $"falls through to the later rules (start with `when {slot} is unknown -> Stop`)");

                foreach (var test in negatedFirst.DistinctBy(t => t.Span.Line))
                    Warn(test.Span, $"pattern '{pattern.Name}': turnout slot '{slot}' tested negated at line {test.Span.Line} before any " +
                                    "`is unknown` test: an unknown turnout matches it");
            }
        }

        /// <summary>
        /// True when a group, once its condition holds, always produces an outcome: its own body has an <c>otherwise</c>.
        /// Otherwise a case its children don't match falls through to the rules after the group, so it is no guard.
        /// An <c>otherwise</c> in a nested group doesn't count: that group can itself be skipped.
        /// </summary>
        private static bool AlwaysDecides(WhenGroup group) => group.Body.Any(n => n is OtherwiseRule);

        /// <summary>True when <paramref name="condition"/> holds for every unknown value of <paramref name="slot"/>: one of its or-ed parts is <c>slot is unknown</c>.</summary>
        private static bool IsUnknownGuard(Condition condition, string slot) => condition switch
        {
            OrCondition o => IsUnknownGuard(o.Left, slot) || IsUnknownGuard(o.Right, slot),
            IsCondition c => c.Slot == slot && !c.Negated && c.Values.Any(v => SlotWords.Is(v, SlotWords.Unknown)),
            NotCondition { Inner: IsCondition c } => c.Slot == slot && c.Negated && c.Values.Any(v => SlotWords.Is(v, SlotWords.Unknown)),
            _ => false
        };

        /// <summary>Every <c>is</c> test in rule order, with whether it is negated overall (its own <c>not</c> and any enclosing ones).</summary>
        private static IEnumerable<(IsCondition Test, bool Negated)> Tests(IEnumerable<RuleNode> nodes)
        {
            foreach (var node in nodes)
            {
                switch (node)
                {
                    case WhenRule rule:
                        foreach (var t in Tests(rule.When, false)) yield return t;
                        break;
                    case WhenGroup group:
                        foreach (var t in Tests(group.When, false)) yield return t;
                        foreach (var t in Tests(group.Body)) yield return t;
                        break;
                }
            }
        }

        private static IEnumerable<(IsCondition Test, bool Negated)> Tests(Condition condition, bool negated) => condition switch
        {
            IsCondition c => [(c, negated != c.Negated)],
            AndCondition a => Tests(a.Left, negated).Concat(Tests(a.Right, negated)),
            OrCondition o => Tests(o.Left, negated).Concat(Tests(o.Right, negated)),
            NotCondition n => Tests(n.Inner, !negated),
            _ => []
        };

        private void Warn(SourceSpan at, string message) => _diagnostics.Add(new Diagnostic(DiagnosticSeverity.Warning, at, message));
    }
}
