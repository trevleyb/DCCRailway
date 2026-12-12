using System.Text;

namespace DCCRailway.Service.Rules;

/// <summary>
/// Hand-written parser for the rule-book text form: line-based, with an indentation stack for blocks and recursive
/// descent for conditions. It never throws: problems become diagnostics, and parsing carries on at the next line at
/// the same or a lower indentation.
/// </summary>
public static partial class RuleBookParser
{
    public static RuleBookParseResult Parse(string text, string file)
    {
        file ??= "";
        var diagnostics = new List<Diagnostic>();
        try
        {
            return new Parser(text ?? "", file, diagnostics).Run();
        }
        catch (Exception ex)
        {
            // A safety net only: every known failure is reported as a diagnostic by the parser itself.
            diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, new SourceSpan(file, 1, 1), $"internal parser error: {ex.GetType().Name}"));
            return new RuleBookParseResult(null, diagnostics);
        }
    }

    private const int MaxDepth = 100;

    private static SlotKind? ParseSlotKind(string word) => word.ToLowerInvariant() switch
    {
        "block" => SlotKind.Block,
        "turnout" => SlotKind.Turnout,
        "signal" => SlotKind.Signal,
        _ => null
    };
    private static readonly string[] LampColours = ["red", "yellow", "green", "lunar", "white"];

    private enum Tok { Word, Str, LParen, RParen, Comma, Colon, Equals, Plus, Bar, Arrow }

    private sealed record Token(Tok Kind, string Text, int Col)
    {
        public bool IsWord(string w) => Kind == Tok.Word && string.Equals(Text, w, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>One line of content: comments removed, blank and comment-only lines folded into <see cref="Leading"/>.</summary>
    private sealed record Line(int No, int Indent, int Col, string Text, IReadOnlyList<string> Leading, string? Trailing);

    /// <summary>Thrown inside one line's parse to abandon that line; always caught in <see cref="Parser"/>.</summary>
    private sealed class LineError(int col, string message) : Exception(message)
    {
        public int Col { get; } = col;
    }

    private sealed partial class Parser
    {
        private readonly string _file;
        private readonly List<Diagnostic> _diags;
        private readonly List<Line> _lines = [];
        private int _pos;
        private IReadOnlyList<string> _endComments = [];

        public Parser(string text, string file, List<Diagnostic> diags)
        {
            _file = file;
            _diags = diags;
            Split(text);
        }

        private static readonly Trivia NoTrivia = new([], null);

        private void Error(int line, int col, string message) =>
            _diags.Add(new Diagnostic(DiagnosticSeverity.Error, new SourceSpan(_file, line, col), message));

        private void Warning(int line, int col, string message) =>
            _diags.Add(new Diagnostic(DiagnosticSeverity.Warning, new SourceSpan(_file, line, col), message));

        private SourceSpan Span(Line l) => new(_file, l.No, l.Col);

        private static Trivia TriviaOf(Line l) => new(l.Leading, l.Trailing);

        // ---------------------------------------------------------------- top level

        public RuleBookParseResult Run()
        {
            string? name = null, extends = null, source = null, stop = null;
            var header = new List<string>();
            SourceSpan? bookSpan = null;
            var bookSeen = false;
            var aspects = new List<AspectDef>();
            var patterns = new List<PatternDef>();

            while (_pos < _lines.Count)
            {
                var line = _lines[_pos++];
                if (line.Indent > 0)
                {
                    Error(line.No, line.Col, "unexpected indent");
                    SkipChildren(0);
                    continue;
                }

                var toks = Lex(line);
                if (toks.Count == 0) continue;
                if (toks[0].Kind != Tok.Word)
                {
                    Error(line.No, toks[0].Col, $"unexpected '{toks[0].Text}'; expected a keyword (book, extends, source, stop, aspects, pattern or table)");
                    SkipChildren(0);
                    continue;
                }

                var keyword = toks[0].Text.ToLowerInvariant();
                if (keyword is "book" or "extends" or "source" or "stop" or "aspects")
                {
                    header.AddRange(line.Leading);
                    if (keyword != "aspects" && line.Trailing != null) header.Add(line.Trailing);
                }

                switch (keyword)
                {
                    case "book":
                        bookSeen = true;
                        bookSpan ??= Span(line);
                        if (!HeaderString(line, toks, ref name)) name ??= "";
                        break;
                    case "extends": HeaderString(line, toks, ref extends); break;
                    case "source": HeaderString(line, toks, ref source); break;
                    case "stop": HeaderString(line, toks, ref stop); break;
                    case "aspects":
                        if (toks.Count > 1) Error(line.No, toks[1].Col, $"unexpected '{toks[1].Text}' after 'aspects'");
                        ParseAspects(line, aspects, header);
                        break;
                    case "pattern":
                    {
                        var p = ParsePattern(line, toks, PatternForm.Text);
                        if (p != null) patterns.Add(p);
                        break;
                    }
                    case "table":
                    {
                        var p = ParsePattern(line, toks, PatternForm.Table);
                        if (p != null) patterns.Add(p);
                        break;
                    }
                    default:
                        Error(line.No, toks[0].Col, $"unknown keyword '{toks[0].Text}'");
                        SkipChildren(0);
                        break;
                }
            }

            if (name == null || bookSpan == null)
            {
                if (!bookSeen)
                    Error(1, 1, "missing 'book' line: a rule book starts with book \"name\"");
                return new RuleBookParseResult(null, _diags);
            }

            return new RuleBookParseResult(new RuleBook(name, extends, source, stop, aspects, patterns, new Trivia(header, null), bookSpan, _endComments), _diags);
        }

        private void SkipChildren(int indent)
        {
            while (_pos < _lines.Count && _lines[_pos].Indent > indent) _pos++;
        }

        /// <summary>Reads <c>keyword "text"</c>. Returns true when it set <paramref name="target"/>.</summary>
        private bool HeaderString(Line line, List<Token> toks, ref string? target)
        {
            var keyword = toks[0].Text.ToLowerInvariant();
            ReportChildren(line);

            if (toks.Count < 2 || toks[1].Kind != Tok.Str)
            {
                Error(line.No, toks.Count < 2 ? line.Col + line.Text.Length : toks[1].Col, $"expected a quoted name after '{keyword}', for example {keyword} \"name\"");
                return false;
            }

            if (toks.Count > 2)
            {
                Error(line.No, toks[2].Col, $"unexpected '{toks[2].Text}' after the quoted text");
                return false;
            }

            if (target != null)
            {
                Error(line.No, toks[0].Col, $"'{keyword}' is already set");
                return false;
            }

            target = toks[1].Text;
            return true;
        }

        /// <summary>Lines indented under a line that can't have any: one error, then they are skipped.</summary>
        private void ReportChildren(Line line)
        {
            if (_pos < _lines.Count && _lines[_pos].Indent > line.Indent)
            {
                var child = _lines[_pos];
                Error(child.No, child.Col, "unexpected indent");
                SkipChildren(line.Indent);
            }
        }

        /// <summary>
        /// Yields the lines of a block (those indented deeper than <paramref name="parent"/>), all at one indentation.
        /// A line at any other indentation is reported and skipped together with its children.
        /// </summary>
        private bool NextInBlock(int parent, ref int block, out Line line)
        {
            while (_pos < _lines.Count)
            {
                var l = _lines[_pos];
                if (l.Indent <= parent) break;
                if (block < 0) block = l.Indent;
                _pos++;
                if (l.Indent == block)
                {
                    line = l;
                    return true;
                }

                Error(l.No, l.Col, l.Indent > block ? "unexpected indent" : "indentation doesn't match the lines above it");
                SkipChildren(Math.Min(l.Indent, block));
            }

            line = null!;
            return false;
        }

        // ---------------------------------------------------------------- aspects

        private void ParseAspects(Line header, List<AspectDef> into, List<string> bookHeader)
        {
            var first = into.Count;
            var block = -1;
            while (NextInBlock(header.Indent, ref block, out var line))
            {
                ReportChildren(line);
                try
                {
                    into.Add(ParseAspect(line));
                }
                catch (LineError e)
                {
                    Error(line.No, e.Col, e.Message);
                }
            }

            // A comment on the 'aspects' line itself rides with the first aspect (or the header if there is none).
            if (header.Trailing == null) return;
            if (into.Count > first)
            {
                var a = into[first];
                into[first] = a with { Trivia = new Trivia([header.Trailing, .. a.Trivia.Leading], a.Trivia.Trailing) };
            }
            else bookHeader.Add(header.Trailing);
        }

        private AspectDef ParseAspect(Line line)
        {
            var toks = Lex(line);
            var eq = toks.FindIndex(t => t.Kind == Tok.Equals);
            if (eq < 0) throw new LineError(line.Col + line.Text.Length, "expected '=' in an aspect: Name = head lamp, head lamp");
            if (eq == 0) throw new LineError(toks[0].Col, "expected an aspect name before '='");
            string name;
            if (toks[0].Kind == Tok.Str && eq == 1)
            {
                name = toks[0].Text.Trim();
                if (name.Length == 0) throw new LineError(toks[0].Col, "an aspect name in quotes can't be empty");
            }
            else
            {
                foreach (var t in toks.Take(eq))
                    if (t.Kind != Tok.Word) throw new LineError(t.Col, $"unexpected '{t.Text}' in an aspect name");
                name = line.Text[..(toks[eq].Col - line.Col)].Trim();
            }

            var heads = new List<HeadLamps>();
            var i = eq + 1;
            if (i >= toks.Count) throw new LineError(line.Col + line.Text.Length, "expected a head and a lamp colour after '='");

            while (true)
            {
                if (i >= toks.Count || toks[i].Kind != Tok.Word)
                    throw new LineError(i < toks.Count ? toks[i].Col : line.Col + line.Text.Length, "expected a head name, for example 'top'");
                var head = toks[i++].Text;
                var lamps = new List<LampSetting>();
                while (true)
                {
                    var mode = LampMode.On;
                    if (i < toks.Count && toks[i].IsWord("flashing"))
                    {
                        mode = LampMode.Flash;
                        i++;
                    }

                    if (i >= toks.Count || toks[i].Kind != Tok.Word)
                        throw new LineError(i < toks.Count ? toks[i].Col : line.Col + line.Text.Length, $"expected a lamp colour for head '{head}' ({string.Join(", ", LampColours)})");
                    var colour = toks[i].Text.ToLowerInvariant();
                    if (!LampColours.Contains(colour))
                        throw new LineError(toks[i].Col, $"unknown lamp colour '{toks[i].Text}' (expected {string.Join(", ", LampColours)})");
                    lamps.Add(new LampSetting(colour, mode));
                    i++;
                    if (i < toks.Count && toks[i].Kind == Tok.Plus) { i++; continue; }
                    break;
                }

                heads.Add(new HeadLamps(head, lamps));
                if (i >= toks.Count) break;
                if (toks[i].Kind != Tok.Comma) throw new LineError(toks[i].Col, $"unexpected '{toks[i].Text}'; expected ',' between heads");
                i++;
            }

            return new AspectDef(name, heads, TriviaOf(line), Span(line));
        }

        // ---------------------------------------------------------------- patterns

        private PatternDef? ParsePattern(Line header, List<Token> toks, PatternForm form)
        {
            var keyword = toks[0].Text.ToLowerInvariant();
            string name;
            var slots = new List<string>();
            Dictionary<string, SlotKind>? declared = null;
            try
            {
                if (toks.Count < 2 || toks[1].Kind != Tok.Word)
                    throw new LineError(toks.Count < 2 ? header.Col + header.Text.Length : toks[1].Col, $"expected a name after '{keyword}', for example {keyword} name(slot, slot)");
                name = toks[1].Text;
                if (toks.Count < 3 || toks[2].Kind != Tok.LParen)
                    throw new LineError(toks.Count < 3 ? header.Col + header.Text.Length : toks[2].Col, $"expected '(' and the slot names after '{name}'");

                var i = 3;
                if (i < toks.Count && toks[i].Kind == Tok.RParen)
                {
                    i++;
                }
                else
                {
                    while (true)
                    {
                        if (i >= toks.Count) throw new LineError(toks[2].Col, "unclosed '('");
                        if (toks[i].Kind != Tok.Word) throw new LineError(toks[i].Col, $"expected a slot name, found '{toks[i].Text}'");
                        var slot = toks[i].Text;
                        // Reported, not thrown: the rest of the header still parses. The compiler tolerates the repeat.
                        if (slots.Contains(slot)) Error(header.No, toks[i].Col, $"slot '{slot}' appears twice");
                        i++;
                        slots.Add(slot);
                        if (i < toks.Count && toks[i].Kind == Tok.Colon)
                        {
                            i++;
                            if (i >= toks.Count || toks[i].Kind != Tok.Word || ParseSlotKind(toks[i].Text) is not { } kind)
                                throw new LineError(i < toks.Count ? toks[i].Col : header.Col + header.Text.Length,
                                    $"expected a slot kind after '{slot}:' (block, turnout or signal)");
                            (declared ??= new Dictionary<string, SlotKind>(StringComparer.Ordinal))[slot] = kind;
                            i++;
                        }

                        if (i >= toks.Count) throw new LineError(toks[2].Col, "unclosed '('");
                        if (toks[i].Kind == Tok.Comma) { i++; continue; }
                        if (toks[i].Kind == Tok.RParen) { i++; break; }
                        throw new LineError(toks[i].Col, $"unexpected '{toks[i].Text}'; expected ',' or ')'");
                    }
                }

                if (i < toks.Count) throw new LineError(toks[i].Col, $"unexpected '{toks[i].Text}' after the slot list");
            }
            catch (LineError e)
            {
                Error(header.No, e.Col, e.Message);
                SkipChildren(header.Indent);
                return null;
            }

            if (form == PatternForm.Table) return ParseTable(header, name, slots, declared);

            var body = ParseRules(header.Indent, 0);
            if (body.Count == 0) Warning(header.No, header.Col, $"pattern '{name}' has no rules, so it always shows the stop aspect");
            return new PatternDef(name, slots, body, form, TriviaOf(header), Span(header), declared);
        }

        private List<RuleNode> ParseRules(int parentIndent, int depth)
        {
            var nodes = new List<RuleNode>();
            var block = -1;
            while (NextInBlock(parentIndent, ref block, out var line))
            {
                var node = ParseRule(line, depth);
                if (node != null) nodes.Add(node);
            }

            return nodes;
        }

        private RuleNode? ParseRule(Line line, int depth)
        {
            var toks = Lex(line);
            try
            {
                if (toks[0].Kind != Tok.Word)
                    throw new LineError(toks[0].Col, $"unexpected '{toks[0].Text}'; expected 'when' or 'otherwise'");

                switch (toks[0].Text.ToLowerInvariant())
                {
                    case "when":
                    {
                        var conditions = new ConditionParser(this, line, toks, 1);
                        var when = conditions.ParseAll();
                        var i = conditions.Position;
                        if (i < toks.Count && toks[i].Kind == Tok.Arrow)
                        {
                            var aspect = AspectAfterArrow(line, toks, i + 1);
                            ReportChildren(line);
                            return new WhenRule(when, aspect, TriviaOf(line), Span(line));
                        }

                        if (i < toks.Count) throw new LineError(toks[i].Col, $"unexpected '{toks[i].Text}'; expected '->' and an aspect, or the end of the line");

                        // No arrow: a group, whose indented rules apply only when the condition holds.
                        if (depth >= MaxDepth) throw new LineError(toks[0].Col, "groups are nested too deeply");
                        var body = ParseRules(line.Indent, depth + 1);
                        if (body.Count == 0)
                            throw new LineError(line.Col + line.Text.Length, "expected '->' and an aspect, or indented rules");
                        return new WhenGroup(when, body, TriviaOf(line), Span(line));
                    }
                    case "otherwise":
                    {
                        if (toks.Count < 2 || toks[1].Kind != Tok.Arrow)
                            throw new LineError(toks.Count < 2 ? line.Col + line.Text.Length : toks[1].Col, "expected '->' and an aspect after 'otherwise'");
                        var aspect = AspectAfterArrow(line, toks, 2);
                        ReportChildren(line);
                        return new OtherwiseRule(aspect, TriviaOf(line), Span(line));
                    }
                    default:
                        throw new LineError(toks[0].Col, $"unknown keyword '{toks[0].Text}' (expected 'when' or 'otherwise')");
                }
            }
            catch (LineError e)
            {
                Error(line.No, e.Col, e.Message);
                SkipChildren(line.Indent);
                return null;
            }
        }

        private static string AspectAfterArrow(Line line, List<Token> toks, int i)
        {
            if (i >= toks.Count) throw new LineError(line.Col + line.Text.Length, "expected an aspect name after '->'");
            if (toks[i].Kind == Tok.Str)
            {
                if (i + 1 < toks.Count) throw new LineError(toks[i + 1].Col, $"unexpected '{toks[i + 1].Text}' after the quoted aspect name");
                var q = toks[i].Text.Trim();
                if (q.Length == 0) throw new LineError(toks[i].Col, "an aspect name in quotes can't be empty");
                return q;
            }

            for (var k = i; k < toks.Count; k++)
                if (toks[k].Kind != Tok.Word) throw new LineError(toks[k].Col, $"unexpected '{toks[k].Text}' in an aspect name");
            return line.Text[(toks[i].Col - line.Col)..].Trim();
        }
    }
}
