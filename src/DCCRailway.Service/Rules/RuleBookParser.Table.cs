namespace DCCRailway.Service.Rules;

public static partial class RuleBookParser
{
    private sealed partial class Parser
    {
        // ---------------------------------------------------------------- table form

        /// <summary>One cell of a table line: its tokens, where it starts, and the column just after it (its closing bar, or the end of the line).</summary>
        private sealed record Cell(List<Token> Tokens, int Start, int EndCol);

        /// <summary>
        /// Parses the body of <c>table name(slots)</c>: a header row of slot names ending in <c>aspect</c>, then one rule per row.
        /// Comments on the header row have no node of their own, so they ride at the front of the first rule (or on the table
        /// itself when there are no rows).
        /// </summary>
        private PatternDef? ParseTable(Line tableLine, string name, List<string> slots, IReadOnlyDictionary<string, SlotKind>? declared)
        {
            var block = -1;
            if (!NextInBlock(tableLine.Indent, ref block, out var headerLine))
            {
                Error(tableLine.No, tableLine.Col, $"table '{name}' needs a header row ending in 'aspect'");
                return null;
            }

            ReportChildren(headerLine);
            List<string> columns;
            try
            {
                columns = ParseTableHeader(headerLine, name, slots);
            }
            catch (LineError e)
            {
                Error(headerLine.No, e.Col, e.Message);
                SkipChildren(tableLine.Indent);
                return null;
            }

            var carried = new List<string>(headerLine.Leading);
            if (headerLine.Trailing != null) carried.Add(headerLine.Trailing);

            var body = new List<RuleNode>();
            while (NextInBlock(tableLine.Indent, ref block, out var rowLine))
            {
                ReportChildren(rowLine);
                try
                {
                    var rule = ParseTableRow(rowLine, columns);
                    if (carried.Count > 0)
                    {
                        rule = rule with { Trivia = new Trivia([.. carried, .. rule.Trivia.Leading], rule.Trivia.Trailing) };
                        carried.Clear();
                    }

                    body.Add(rule);
                }
                catch (LineError e)
                {
                    Error(rowLine.No, e.Col, e.Message);
                }
            }

            if (body.Count == 0) Warning(tableLine.No, tableLine.Col, $"table '{name}' has no rows, so it always shows the stop aspect");
            var trivia = TriviaOf(tableLine);
            if (carried.Count > 0) trivia = trivia with { Leading = [.. trivia.Leading, .. carried] };
            return new PatternDef(name, slots, body, PatternForm.Table, trivia, Span(tableLine), declared);
        }

        /// <summary>Returns the slot named by each column except the last (which must be <c>aspect</c>).</summary>
        private List<string> ParseTableHeader(Line line, string table, List<string> slots)
        {
            var cells = SplitCells(line, Lex(line));
            var columns = new List<string>();
            var aspectSeen = false;
            for (var i = 0; i < cells.Count; i++)
            {
                var cell = cells[i];
                if (cell.Tokens.Count == 0) throw new LineError(cell.EndCol, "empty column name in the header row");
                if (cell.Tokens.Count > 1 || cell.Tokens[0].Kind != Tok.Word)
                    throw new LineError(cell.Tokens[0].Col, $"expected a slot name or 'aspect' in the header row, found '{cell.Tokens[0].Text}'");

                var token = cell.Tokens[0];
                if (token.IsWord("aspect"))
                {
                    if (i != cells.Count - 1) throw new LineError(token.Col, "the 'aspect' column must be the last one");
                    aspectSeen = true;
                    continue;
                }

                if (!slots.Contains(token.Text))
                    throw new LineError(token.Col, $"'{token.Text}' is not a slot of '{table}' (slots: {string.Join(", ", slots)})");
                if (columns.Contains(token.Text)) throw new LineError(token.Col, $"column '{token.Text}' appears twice");
                columns.Add(token.Text);
            }

            if (!aspectSeen) throw new LineError(line.Col, "the header row must end with an 'aspect' column");
            return columns;
        }

        private RuleNode ParseTableRow(Line line, List<string> columns)
        {
            var toks = Lex(line);
            var cells = SplitCells(line, toks);
            var expected = columns.Count + 1;
            if (cells.Count != expected)
            {
                // Too few: point at the end of the row. Too many: point at the bar that starts the first extra cell.
                var col = cells.Count < expected ? line.Col + line.Text.Length : cells[expected - 1].EndCol;
                throw new LineError(col, $"this row has {cells.Count} cells but the header has {expected} columns");
            }

            Condition? when = null;
            for (var i = 0; i < columns.Count; i++)
            {
                var cell = ParseCondition(line, columns[i], cells[i]);
                if (cell == null) continue;
                when = when == null ? cell : new AndCondition(when, cell, Span(line));
            }

            var aspectCell = cells[^1];
            if (aspectCell.Tokens.Count == 0) throw new LineError(aspectCell.EndCol, "expected an aspect name in the aspect column");
            var aspect = AspectAfterArrow(line, toks, toks.Count - aspectCell.Tokens.Count);

            return when == null
                ? new OtherwiseRule(aspect, TriviaOf(line), Span(line))
                : new WhenRule(when, aspect, TriviaOf(line), Span(line));
        }

        /// <summary>A condition cell: <c>-</c> is any value (null), <c>a/b</c> lists alternatives, <c>!x</c> negates.</summary>
        private IsCondition? ParseCondition(Line line, string slot, Cell cell)
        {
            var tokens = cell.Tokens;
            if (tokens.Count == 0) throw new LineError(cell.EndCol, "empty cell (use - for any value)");
            if (tokens.Count == 1 && tokens[0].Kind == Tok.Word && tokens[0].Text == "-") return null;

            var negated = false;
            var values = new List<string>();
            var pieces = new List<string>();

            void EndValue(int col)
            {
                if (pieces.Count == 0) throw new LineError(col, "empty value in a cell (use - for any value)");
                values.Add(string.Join(' ', pieces));
                pieces.Clear();
            }

            for (var t = 0; t < tokens.Count; t++)
            {
                var token = tokens[t];
                if (token.Kind == Tok.Str)
                {
                    var q = token.Text.Trim();
                    if (q.Length == 0) throw new LineError(token.Col, "a value in quotes can't be empty");
                    pieces.Add(q);
                    continue;
                }

                if (token.Kind != Tok.Word) throw new LineError(token.Col, $"unexpected '{token.Text}' in a cell");

                var text = token.Text;
                if (t == 0 && text.StartsWith('!'))
                {
                    negated = true;
                    text = text[1..];
                }

                var parts = text.Split('/');
                for (var j = 0; j < parts.Length; j++)
                {
                    if (j > 0) EndValue(token.Col);
                    if (parts[j].Length > 0) pieces.Add(parts[j]);
                }
            }

            EndValue(tokens[^1].Col);
            return new IsCondition(slot, values, negated, new SourceSpan(_file, line.No, tokens[0].Col));
        }

        /// <summary>Splits one line's tokens at its <c>|</c> bars.</summary>
        private static List<Cell> SplitCells(Line line, List<Token> tokens)
        {
            var cells = new List<Cell>();
            var current = new List<Token>();
            foreach (var token in tokens)
            {
                if (token.Kind != Tok.Bar)
                {
                    current.Add(token);
                    continue;
                }

                cells.Add(new Cell(current, current.Count > 0 ? current[0].Col : token.Col, token.Col));
                current = [];
            }

            cells.Add(new Cell(current, current.Count > 0 ? current[0].Col : line.Col + line.Text.Length, line.Col + line.Text.Length));
            return cells;
        }
    }
}
