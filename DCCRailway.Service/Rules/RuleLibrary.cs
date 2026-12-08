using System.Text;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Rules;

/// <summary>
/// A pattern ready to evaluate. <see cref="Book"/> is the book that defines it (an inherited pattern keeps its
/// parent's name). <see cref="Slots"/> lists the header's slots in order with their declared or inferred kinds; an
/// undeclared slot whose kind can't be told (never used, or ambiguous) is left out and reported.
/// <see cref="HeaderSlots"/> is each slot named in the header, once and in order, including those left out of <see cref="Slots"/>.
/// </summary>
public sealed record CompiledPattern(string Name, string Book, IReadOnlyDictionary<string, SlotKind> Slots,
    IReadOnlyList<RuleNode> Body, SourceSpan Span, IReadOnlyList<string> HeaderSlots);

/// <summary>Compares aspect names case-insensitively, ignoring leading, trailing and repeated inner whitespace.</summary>
public sealed class AspectNameComparer : IEqualityComparer<string>
{
    public static AspectNameComparer Instance { get; } = new();

    private AspectNameComparer() { }

    public static string Normalize(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var word in name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(word.ToUpperInvariant());
        }

        return sb.ToString();
    }

    public bool Equals(string? x, string? y) =>
        x == null || y == null ? x == y : string.Equals(Normalize(x), Normalize(y), StringComparison.Ordinal);

    public int GetHashCode(string obj) => StringComparer.Ordinal.GetHashCode(Normalize(obj));
}

/// <summary>A book with its <c>extends</c> chain applied: its own aspects and patterns plus the inherited ones.</summary>
public sealed class ResolvedBook
{
    internal ResolvedBook(string name, string stopAspect, IReadOnlyDictionary<string, AspectDef> aspects,
        IReadOnlyDictionary<string, CompiledPattern> patterns)
    {
        Name = name;
        StopAspect = stopAspect;
        Aspects = aspects;
        Patterns = patterns;
    }

    public string Name { get; }

    /// <summary>The safe aspect, as written in the aspects section.</summary>
    public string StopAspect { get; }

    /// <summary>Keyed by the name as written; looked up with <see cref="AspectNameComparer"/>.</summary>
    public IReadOnlyDictionary<string, AspectDef> Aspects { get; }

    /// <summary>Keyed by pattern name (ordinal).</summary>
    public IReadOnlyDictionary<string, CompiledPattern> Patterns { get; }

    /// <summary>The aspect's name as written in the book, or null if the book has no such aspect.</summary>
    public string? CanonicalAspect(string name) => Aspects.TryGetValue(name, out var def) ? def.Name : null;

    /// <summary>The book as a signal system: Id = book name; aspect → head → lamp → "on" | "flash". Unlisted lamps are off.</summary>
    public SignalSystemConfig ToSignalSystem()
    {
        var aspects = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>>(AspectNameComparer.Instance);
        foreach (var aspect in Aspects.Values)
        {
            var heads = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var head in aspect.Heads)
            {
                if (!heads.TryGetValue(head.Head, out var lamps))
                    heads[head.Head] = lamps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var lamp in head.Lamps) lamps[lamp.Colour] = lamp.Mode == LampMode.Flash ? "flash" : "on";
            }

            aspects[aspect.Name] = heads.ToDictionary(h => h.Key, h => (IReadOnlyDictionary<string, string>)h.Value, StringComparer.OrdinalIgnoreCase);
        }

        return new SignalSystemConfig(Name, aspects);
    }
}

public sealed record RuleLibraryLoad(RuleLibrary Library, IReadOnlyList<Diagnostic> Diagnostics);

/// <summary>
/// Every loaded rule book, resolved. Loading never throws: problems become diagnostics. A book that can't be resolved
/// (missing or looping parent, no usable stop aspect) is left out; other errors are reported and the book still loads.
/// </summary>
public sealed class RuleLibrary
{
    private readonly Dictionary<string, ResolvedBook> _books;

    private RuleLibrary(Dictionary<string, ResolvedBook> books) => _books = books;

    public static RuleLibrary Empty { get; } = new(new Dictionary<string, ResolvedBook>(StringComparer.OrdinalIgnoreCase));

    public IReadOnlyCollection<ResolvedBook> Books => _books.Values;

    /// <summary>Finds a book by name, case-insensitively.</summary>
    public bool TryGetBook(string name, out ResolvedBook book) => _books.TryGetValue(name, out book!);

    /// <summary>Loads the config's rule books: <see cref="RailwayConfig.RuleBooks"/>, each from <see cref="RailwayConfig.RuleBookTexts"/>
    /// if it has an unsaved text there, otherwise from its file.</summary>
    public static RuleLibraryLoad Load(RailwayConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return Load(config.RuleBooks, config.BaseDirectory, config.RuleBookTexts);
    }

    /// <summary>Reads and resolves the books at <paramref name="paths"/>; relative paths are taken from <paramref name="baseDirectory"/>.
    /// A path in <paramref name="texts"/> is taken from there instead of read. Diagnostics name each file by the path as given.</summary>
    public static RuleLibraryLoad Load(IEnumerable<string> paths, string baseDirectory, IReadOnlyDictionary<string, string>? texts = null)
    {
        var books = new List<(string File, string Text)>();
        var diagnostics = new List<Diagnostic>();
        foreach (var path in paths)
        {
            if (texts != null && texts.TryGetValue(path, out var text))
            {
                books.Add((path, text));
                continue;
            }

            try
            {
                books.Add((path, File.ReadAllText(Path.Combine(baseDirectory ?? "", path))));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, new SourceSpan(path, 1, 1), $"can't read rule book: {ex.Message}"));
            }
        }

        var load = FromTexts(books);
        diagnostics.AddRange(load.Diagnostics);
        return new RuleLibraryLoad(load.Library, diagnostics);
    }

    /// <summary>
    /// Each book's declared name → its path, for the books at <paramref name="paths"/> that can be read and declare a name
    /// (the first path wins a name declared twice; loading reports the duplicate). Names compare without case.
    /// </summary>
    public static IReadOnlyDictionary<string, string> DeclaredNames(IEnumerable<string> paths, string baseDirectory)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            string text;
            try
            {
                text = File.ReadAllText(Path.Combine(baseDirectory ?? "", path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                continue;
            }

            if (DeclaredName(text) is { } name) names.TryAdd(name, path);
        }

        return names;
    }

    /// <summary>The name a book's text declares (<c>book "name"</c>), or null if it declares none.</summary>
    public static string? DeclaredName(string text) =>
        RuleBookParser.Parse(text, "") is { Book: { Name: { Length: > 0 } name } } ? name : null;

    /// <summary>Parses and resolves books given as text (for tests and the UI).</summary>
    public static RuleLibraryLoad FromTexts(IEnumerable<(string File, string Text)> books)
    {
        var diagnostics = new List<Diagnostic>();
        var parsed = new Dictionary<string, RuleBook>(StringComparer.OrdinalIgnoreCase);
        foreach (var (file, text) in books)
        {
            var result = RuleBookParser.Parse(text, file);
            diagnostics.AddRange(result.Diagnostics);
            if (result.Book is not { } book) continue;
            if (parsed.TryGetValue(book.Name, out var first))
            {
                Error(diagnostics, book.Span, $"book '{book.Name}' is already loaded from {first.Span.File}");
                continue;
            }

            parsed[book.Name] = book;
        }

        var resolver = new Resolver(parsed, diagnostics);
        foreach (var book in parsed.Values) resolver.Resolve(book, []);
        return new RuleLibraryLoad(new RuleLibrary(resolver.Resolved), diagnostics);
    }

    private static void Error(List<Diagnostic> diagnostics, SourceSpan at, string message) =>
        diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, at, message));

    private sealed class Resolver(Dictionary<string, RuleBook> parsed, List<Diagnostic> diagnostics)
    {
        public Dictionary<string, ResolvedBook> Resolved { get; } = new(StringComparer.OrdinalIgnoreCase);

        private readonly HashSet<string> _failed = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Resolves <paramref name="book"/> (parents first). Returns null when it can't be resolved.</summary>
        public ResolvedBook? Resolve(RuleBook book, List<RuleBook> path)
        {
            if (Resolved.TryGetValue(book.Name, out var done)) return done;
            if (_failed.Contains(book.Name)) return null;

            var loopStart = path.FindIndex(b => string.Equals(b.Name, book.Name, StringComparison.OrdinalIgnoreCase));
            if (loopStart >= 0)
            {
                // Every book in the loop reports it, each starting from itself.
                var loop = path.Skip(loopStart).ToList();
                for (var i = 0; i < loop.Count; i++)
                {
                    var names = loop.Skip(i).Concat(loop.Take(i)).Append(loop[i]).Select(b => b.Name);
                    Error(diagnostics, loop[i].Span, $"book '{loop[i].Name}' extends itself: {string.Join(" -> ", names)}");
                    _failed.Add(loop[i].Name);
                }

                return null;
            }

            ResolvedBook? parent = null;
            if (book.Extends != null)
            {
                if (!parsed.TryGetValue(book.Extends, out var parentBook))
                    return Fail(book, $"book '{book.Name}' extends '{book.Extends}', which isn't loaded");

                path.Add(book);
                parent = Resolve(parentBook, path);
                path.RemoveAt(path.Count - 1);
                if (_failed.Contains(book.Name)) return null;     // it was part of a loop
                if (parent == null) return Fail(book, $"book '{book.Name}' extends '{parentBook.Name}', which has errors");
            }

            var resolved = Build(book, parent);
            if (resolved == null) _failed.Add(book.Name);
            else Resolved[book.Name] = resolved;
            return resolved;
        }

        private ResolvedBook? Fail(RuleBook book, string message)
        {
            Error(diagnostics, book.Span, message);
            _failed.Add(book.Name);
            return null;
        }

        private ResolvedBook? Build(RuleBook book, ResolvedBook? parent)
        {
            // Aspects: inherited ones first, in order; one with the same name replaces it in place; new ones follow.
            var list = parent?.Aspects.Values.ToList() ?? [];
            var own = new Dictionary<string, AspectDef>(AspectNameComparer.Instance);
            foreach (var def in book.Aspects)
            {
                if (own.TryGetValue(def.Name, out var first))
                {
                    Error(diagnostics, def.Span, $"aspect '{def.Name}' is defined twice in book '{book.Name}' (first at line {first.Span.Line})");
                    continue;
                }

                own[def.Name] = def;
                var at = list.FindIndex(a => AspectNameComparer.Instance.Equals(a.Name, def.Name));
                if (at >= 0) list[at] = def;
                else list.Add(def);
            }

            var aspects = list.ToDictionary(a => a.Name, AspectNameComparer.Instance);

            string? stop;
            if (book.Stop != null)
            {
                stop = aspects.TryGetValue(book.Stop, out var stopDef) ? stopDef.Name : null;
                if (stop == null)
                {
                    Error(diagnostics, book.Span, $"stop aspect '{book.Stop.Trim()}' is not an aspect of book '{book.Name}'");
                    return null;
                }
            }
            else if (parent != null)
            {
                stop = aspects[parent.StopAspect].Name;
            }
            else
            {
                Error(diagnostics, book.Span, $"book '{book.Name}' has no 'stop' line, so it has no safe aspect (add stop \"<aspect>\")");
                return null;
            }

            var patterns = new Dictionary<string, CompiledPattern>(StringComparer.Ordinal);
            foreach (var (name, pattern) in parent?.Patterns ?? new Dictionary<string, CompiledPattern>()) patterns[name] = pattern;

            // The book exists before its patterns are compiled, so output aspects can be checked against it.
            var resolved = new ResolvedBook(book.Name, stop, aspects, patterns);
            var ownPatterns = new Dictionary<string, PatternDef>(StringComparer.Ordinal);
            foreach (var def in book.Patterns)
            {
                if (ownPatterns.TryGetValue(def.Name, out var first))
                {
                    Error(diagnostics, def.Span, $"pattern '{def.Name}' is defined twice in book '{book.Name}' (first at line {first.Span.Line})");
                    continue;
                }

                ownPatterns[def.Name] = def;
                if (parent != null && parent.Patterns.TryGetValue(def.Name, out var inherited))
                {
                    var inheritedSlots = inherited.HeaderSlots;
                    if (!new HashSet<string>(def.Slots, StringComparer.Ordinal).SetEquals(inheritedSlots))
                        Error(diagnostics, def.Span,
                            $"pattern '{def.Name}' replaces the one in book '{inherited.Book}' but its slots differ " +
                            $"({string.Join(", ", def.Slots)} instead of {string.Join(", ", inheritedSlots)}); keep the same slot names so bindings still work");
                }

                patterns[def.Name] = PatternCompiler.Compile(def, resolved, diagnostics);
            }

            return resolved;
        }
    }
}

/// <summary>The fixed value words of the rule language (case-insensitive).</summary>
internal static class SlotWords
{
    public const string Unknown = "unknown", Clear = "clear", Occupied = "occupied", Normal = "normal", Thrown = "thrown";

    public static bool Is(string value, string word) => string.Equals(value.Trim(), word, StringComparison.OrdinalIgnoreCase);

    /// <summary>The kind a value implies on its own: block and turnout words, null for <c>unknown</c>, otherwise an aspect.</summary>
    public static SlotKind? KindOf(string value) =>
        Is(value, Unknown) ? null
        : Is(value, Clear) || Is(value, Occupied) ? SlotKind.Block
        : Is(value, Normal) || Is(value, Thrown) ? SlotKind.Turnout
        : SlotKind.Signal;
}

/// <summary>Infers slot kinds and checks a pattern's slots and output aspects against its book.</summary>
internal static class PatternCompiler
{
    public static CompiledPattern Compile(PatternDef def, ResolvedBook book, List<Diagnostic> diagnostics)
    {
        // A slot named twice is a parse error; a model built elsewhere may still repeat one, so take each name once.
        var order = def.Slots.Distinct(StringComparer.Ordinal).ToList();
        var header = new HashSet<string>(order, StringComparer.Ordinal);
        var uses = order.ToDictionary(s => s, _ => new List<(string Value, SourceSpan At)>(), StringComparer.Ordinal);

        void Visit(Condition condition)
        {
            switch (condition)
            {
                case IsCondition c when !header.Contains(c.Slot):
                    Error(diagnostics, c.Span, $"'{c.Slot}' is not a slot of pattern '{def.Name}' (slots: {string.Join(", ", def.Slots)})");
                    break;
                case IsCondition c:
                    uses[c.Slot].AddRange(c.Values.Select(v => (v, c.Span)));
                    break;
                case AndCondition a: Visit(a.Left); Visit(a.Right); break;
                case OrCondition o: Visit(o.Left); Visit(o.Right); break;
                case NotCondition n: Visit(n.Inner); break;
            }
        }

        void Walk(IReadOnlyList<RuleNode> nodes)
        {
            foreach (var node in nodes)
            {
                switch (node)
                {
                    case WhenRule r: Visit(r.When); CheckAspect(r.Aspect, r.Span); break;
                    case WhenGroup g: Visit(g.When); Walk(g.Body); break;
                    case OtherwiseRule o: CheckAspect(o.Aspect, o.Span); break;
                }
            }
        }

        void CheckAspect(string aspect, SourceSpan at)
        {
            if (book.CanonicalAspect(aspect) == null) Error(diagnostics, at, $"aspect '{aspect}' is not in book '{book.Name}'");
        }

        Walk(def.Body);

        var slots = new Dictionary<string, SlotKind>(StringComparer.Ordinal);
        foreach (var slot in order)
        {
            SlotKind? declared = def.DeclaredKinds != null && def.DeclaredKinds.TryGetValue(slot, out var d) ? d : null;
            if (uses[slot].Count == 0 && declared == null)
                diagnostics.Add(new Diagnostic(DiagnosticSeverity.Warning, def.Span, $"slot '{slot}' of pattern '{def.Name}' is never used"));
            var kind = declared is { } k ? CheckDeclared(slot, k, uses[slot], book, diagnostics) : InferKind(slot, uses[slot], book, diagnostics);
            if (kind == SlotKind.Signal) RejectUnknown(slot, uses[slot], book, diagnostics);
            if (kind is { } found) slots[slot] = found;
        }

        return new CompiledPattern(def.Name, book.Name, slots, def.Body, def.Span, order);
    }

    /// <summary>
    /// The kinds a value could mean. <c>unknown</c> fits any kind; clear/occupied mean a block and normal/thrown a
    /// turnout, unless the book also has an aspect of that name (such as <c>Clear</c>), when they could mean a signal
    /// too; any other value is an aspect, so a signal.
    /// </summary>
    private static SlotKind[] Candidates(string value, ResolvedBook book) => SlotWords.KindOf(value) switch
    {
        null => [SlotKind.Block, SlotKind.Turnout, SlotKind.Signal],
        SlotKind.Signal => [SlotKind.Signal],
        { } word => book.CanonicalAspect(value) != null ? [word, SlotKind.Signal] : [word]
    };

    /// <summary>
    /// A signal is never unknown to the rules: a never-set signal reads as its stop aspect. So <c>is unknown</c> on a
    /// signal slot would never match, and <c>is not unknown</c> would always match, even a never-set signal: both are
    /// errors, in any spelling (<c>!unknown</c>, <c>a/unknown</c>, <c>a or unknown</c>).
    /// </summary>
    private static void RejectUnknown(string slot, List<(string Value, SourceSpan At)> uses, ResolvedBook book, List<Diagnostic> diagnostics)
    {
        var reported = new HashSet<SourceSpan>();
        foreach (var (value, at) in uses)
            if (SlotWords.Is(value, SlotWords.Unknown) && reported.Add(at))
                Error(diagnostics, at, $"slot '{slot}': an unknown signal reads as its stop aspect; test `is {book.StopAspect}` instead");
    }

    /// <summary>A declared kind wins; every use must fit it.</summary>
    private static SlotKind CheckDeclared(string slot, SlotKind declared, List<(string Value, SourceSpan At)> uses, ResolvedBook book, List<Diagnostic> diagnostics)
    {
        var reported = new HashSet<SourceSpan>();
        foreach (var (value, at) in uses)
        {
            var candidates = Candidates(value, book);
            if (!candidates.Contains(declared) && reported.Add(at))
                Error(diagnostics, at, $"slot '{slot}' is declared a {Name(declared)} but is used as a {Name(candidates[0])} here");
        }

        return declared;
    }

    /// <summary>
    /// An undeclared slot's kind comes from the values that can mean only one kind. When none can (only
    /// <c>unknown</c>, or only words like <c>clear</c> that the book also has as an aspect), the slot is ambiguous and
    /// must be declared. Returns null when the kind can't be told.
    /// </summary>
    private static SlotKind? InferKind(string slot, List<(string Value, SourceSpan At)> uses, ResolvedBook book, List<Diagnostic> diagnostics)
    {
        if (uses.Count == 0) return null;
        var kinds = uses.Select(u => (Candidates: Candidates(u.Value, book), u.Value, u.At)).ToList();

        var definite = kinds.Where(k => k.Candidates.Length == 1).ToList();
        if (definite.Count == 0)
        {
            var hint = kinds.Select(k => SlotWords.KindOf(k.Value)).FirstOrDefault(k => k is SlotKind.Block or SlotKind.Turnout) ?? SlotKind.Block;
            Error(diagnostics, uses[0].At, $"slot '{slot}' is ambiguous: declare it, e.g. {slot}: {Name(hint)} or {slot}: signal");
            return null;
        }

        var first = definite[0];
        var kind = first.Candidates[0];
        var reported = new HashSet<SourceSpan>();
        foreach (var other in kinds.Where(k => !k.Candidates.Contains(kind)))
            if (reported.Add(other.At))
                Error(diagnostics, other.At, $"slot '{slot}' is used as a {Name(other.Candidates[0])} here but as a {Name(kind)} at line {first.At.Line}");

        return kind;
    }

    private static string Name(SlotKind kind) => kind.ToString().ToLowerInvariant();

    private static void Error(List<Diagnostic> diagnostics, SourceSpan at, string message) =>
        diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, at, message));
}
