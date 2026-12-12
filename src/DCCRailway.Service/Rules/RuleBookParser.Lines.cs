namespace DCCRailway.Service.Rules;

public static partial class RuleBookParser
{
    private sealed partial class Parser
    {
        // ---------------------------------------------------------------- reading lines

        private void Split(string text)
        {
            if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];
            var raws = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

            char? fileIndentChar = null;
            var mixedReported = false;
            var previousIndent = 0;
            var pending = new List<string>();

            for (var k = 0; k < raws.Length; k++)
            {
                var raw = raws[k];
                if (raw.Trim().Length == 0) continue;

                var ws = 0;
                while (ws < raw.Length && (raw[ws] == ' ' || raw[ws] == '\t')) ws++;
                var content = raw[ws..];

                var hash = CommentStart(content);
                var comment = hash >= 0 ? content[(hash + 1)..].Trim() : null;
                var code = (hash >= 0 ? content[..hash] : content).TrimEnd();
                if (code.Length == 0)
                {
                    pending.Add(comment ?? "");
                    continue;
                }

                var indent = ws;
                if (ws > 0)
                {
                    fileIndentChar ??= raw[0];
                    var bad = -1;
                    for (var c = 0; c < ws; c++)
                        if (raw[c] != fileIndentChar) { bad = c; break; }

                    if (bad >= 0)
                    {
                        // Report the first one only; treat the line as a sibling of the previous one so it doesn't cascade.
                        if (!mixedReported)
                        {
                            Error(k + 1, bad + 1, $"mixed tabs and spaces in indentation (this file indents with {(fileIndentChar == '\t' ? "tabs" : "spaces")})");
                            mixedReported = true;
                        }

                        indent = previousIndent;
                    }
                }

                _lines.Add(new Line(k + 1, indent, ws + 1, code, pending.ToArray(), comment));
                pending.Clear();
                previousIndent = indent;
            }

            _endComments = pending.ToArray();
        }

        private static int CommentStart(string s)
        {
            var inQuote = false;
            for (var i = 0; i < s.Length; i++)
            {
                if (s[i] == '"') inQuote = !inQuote;
                else if (s[i] == '#' && !inQuote) return i;
            }

            return -1;
        }

        // ---------------------------------------------------------------- lexing one line

        private List<Token> Lex(Line l)
        {
            var tokens = new List<Token>();
            var s = l.Text;
            var i = 0;
            while (i < s.Length)
            {
                var c = s[i];
                var col = l.Col + i;
                if (char.IsWhiteSpace(c)) { i++; continue; }

                switch (c)
                {
                    case '(': tokens.Add(new Token(Tok.LParen, "(", col)); i++; continue;
                    case ')': tokens.Add(new Token(Tok.RParen, ")", col)); i++; continue;
                    case ',': tokens.Add(new Token(Tok.Comma, ",", col)); i++; continue;
                    case ':': tokens.Add(new Token(Tok.Colon, ":", col)); i++; continue;
                    case '=': tokens.Add(new Token(Tok.Equals, "=", col)); i++; continue;
                    case '+': tokens.Add(new Token(Tok.Plus, "+", col)); i++; continue;
                    case '|': tokens.Add(new Token(Tok.Bar, "|", col)); i++; continue;
                    case '→': tokens.Add(new Token(Tok.Arrow, "→", col)); i++; continue;
                    case '"':
                        var end = s.IndexOf('"', i + 1);
                        if (end < 0)
                        {
                            Error(l.No, col, "unterminated string");
                            tokens.Add(new Token(Tok.Str, s[(i + 1)..], col));
                            i = s.Length;
                        }
                        else
                        {
                            tokens.Add(new Token(Tok.Str, s[(i + 1)..end], col));
                            i = end + 1;
                        }

                        continue;
                }

                if (c == '-' && i + 1 < s.Length && s[i + 1] == '>')
                {
                    tokens.Add(new Token(Tok.Arrow, "->", col));
                    i += 2;
                    continue;
                }

                var start = i;
                while (i < s.Length && !IsWordBreak(s, i)) i++;
                tokens.Add(new Token(Tok.Word, s[start..i], col));
            }

            return tokens;
        }

        private static bool IsWordBreak(string s, int i)
        {
            var c = s[i];
            return char.IsWhiteSpace(c) || "(),:=+|\"→".Contains(c) || (c == '-' && i + 1 < s.Length && s[i + 1] == '>');
        }
    }
}
