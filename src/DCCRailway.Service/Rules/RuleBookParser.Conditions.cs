namespace DCCRailway.Service.Rules;

public static partial class RuleBookParser
{
    private sealed partial class Parser
    {
        // ---------------------------------------------------------------- conditions

        /// <summary>Recursive descent over one line's tokens. Precedence: not &gt; and &gt; or.</summary>
        private sealed class ConditionParser(Parser owner, Line line, List<Token> toks, int start)
        {
            private int _i = start;
            private int _depth;

            public int Position => _i;

            public Condition ParseAll() => ParseOr();

            private Token? Peek(int ahead = 0) => _i + ahead < toks.Count ? toks[_i + ahead] : null;

            private int EndCol => line.Col + line.Text.Length;

            private SourceSpan SpanAt(Token t) => new(owner._file, line.No, t.Col);

            private Condition ParseOr()
            {
                var left = ParseAnd();
                while (Peek() is { } t && t.IsWord("or"))
                {
                    _i++;
                    var right = ParseAnd();
                    left = new OrCondition(left, right, left.Span);
                }

                return left;
            }

            private Condition ParseAnd()
            {
                var left = ParseNot();
                while (Peek() is { } t && t.IsWord("and"))
                {
                    _i++;
                    var right = ParseNot();
                    left = new AndCondition(left, right, left.Span);
                }

                return left;
            }

            private Condition ParseNot()
            {
                if (Peek() is { } t && t.IsWord("not"))
                {
                    _i++;
                    if (++_depth > MaxDepth) throw new LineError(t.Col, "conditions are nested too deeply");
                    var inner = ParseNot();
                    _depth--;
                    return new NotCondition(inner, SpanAt(t));
                }

                return ParsePrimary();
            }

            private Condition ParsePrimary()
            {
                var t = Peek() ?? throw new LineError(EndCol, "expected a condition");
                if (t.Kind == Tok.LParen)
                {
                    _i++;
                    if (++_depth > MaxDepth) throw new LineError(t.Col, "conditions are nested too deeply");
                    var inner = ParseOr();
                    _depth--;
                    if (Peek() is not { Kind: Tok.RParen }) throw new LineError(t.Col, "unclosed '('");
                    _i++;
                    return inner;
                }

                return ParseIs();
            }

            private static readonly string[] Reserved = ["when", "otherwise", "is", "and", "or", "not"];

            private Condition ParseIs()
            {
                var slot = Peek() ?? throw new LineError(EndCol, "expected a condition");
                if (slot.Kind != Tok.Word || Reserved.Contains(slot.Text.ToLowerInvariant()))
                    throw new LineError(slot.Col, $"expected a slot name, found '{slot.Text}'");
                _i++;
                if (Peek() is not { } isTok || !isTok.IsWord("is"))
                    throw new LineError(Peek()?.Col ?? EndCol, $"expected 'is' after '{slot.Text}'");
                _i++;

                var negated = false;
                if (Peek() is { } n && n.IsWord("not"))
                {
                    negated = true;
                    _i++;
                }

                var values = new List<string>();
                while (true)
                {
                    values.Add(ReadValue());
                    if (Peek() is { } or && or.IsWord("or") && IsValueContinuation())
                    {
                        _i++;
                        continue;
                    }

                    break;
                }

                return new IsCondition(slot.Text, values, negated, SpanAt(slot));
            }

            /// <summary>A value is a run of words (aspect names can contain spaces) up to and, or, ')' or '->'.</summary>
            private string ReadValue()
            {
                if (Peek() is { Kind: Tok.Str } quoted)
                {
                    _i++;
                    var q = quoted.Text.Trim();
                    if (q.Length == 0) throw new LineError(quoted.Col, "an aspect name in quotes can't be empty");
                    return q;
                }

                var first = _i;
                while (Peek() is { Kind: Tok.Word } w && !w.IsWord("and") && !w.IsWord("or")) _i++;
                if (_i == first) throw new LineError(Peek()?.Col ?? EndCol, "expected a value after 'is'");

                return string.Join(" ", toks.Skip(first).Take(_i - first).Select(x => x.Text));
            }

            /// <summary>At an 'or': true when it separates two values, false when it joins two conditions.</summary>
            private bool IsValueContinuation()
            {
                var next = Peek(1);
                if (next == null) return false;
                if (next.Kind == Tok.LParen || next.IsWord("not")) return false;
                return !(Peek(2) is { } after && next.Kind == Tok.Word && after.IsWord("is"));
            }
        }
    }
}
