using System.Text;
using DCCRailway.Service.Rules;

namespace DCCRailway.Service.Test.Rules;

[TestFixture]
public class RuleBookFormatterTests
{
    private static string FixtureText(string name) =>
        File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "Rules", "Books", name));

    private static RuleBook ParseClean(string text)
    {
        var result = RuleBookParser.Parse(text, "t.rules");
        Assert.That(result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty, string.Join("\n", result.Diagnostics));
        Assert.That(result.Book, Is.Not.Null);
        return result.Book!;
    }

    /// <summary>Parses, formats, parses again, and asserts the two books are the same apart from source spans.</summary>
    private static string AssertRoundTrips(string text)
    {
        var first = ParseClean(text);
        var formatted = RuleBookFormatter.Format(first);
        var second = ParseClean(formatted);
        Assert.That(Dump(second), Is.EqualTo(Dump(first)), "formatted text:\n" + formatted);
        return formatted;
    }

    private static string Squash(string text) => System.Text.RegularExpressions.Regex.Replace(text, " {2,}", " ");

    [TestCase("placeholder-ucor.rules")]
    [TestCase("my-layout.rules")]
    [TestCase("table-forms.rules")]
    public void RoundTrip_EveryFixture(string fixture) => AssertRoundTrips(FixtureText(fixture));

    [TestCase("rules/ucor-1970s.rules")]
    public void RoundTrip_ShippedBook(string sample) =>
        AssertRoundTrips(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", sample)));

    [TestCase("placeholder-ucor.rules")]
    [TestCase("my-layout.rules")]
    [TestCase("table-forms.rules")]
    public void Format_IsStable(string fixture)
    {
        var once = RuleBookFormatter.Format(ParseClean(FixtureText(fixture)));
        var twice = RuleBookFormatter.Format(ParseClean(once));

        Assert.That(twice, Is.EqualTo(once));
        Assert.That(once, Does.Not.Contain("\r"));
        Assert.That(once, Does.EndWith("\n"));
    }

    [Test]
    public void RoundTrip_KeepsComments()
    {
        const string text = """
            # top of the file
            book "Commented"   # about the book
            # before stop
            stop "Stop"

            # before aspects
            aspects   # on the aspects line
              # before clear
              Clear = top green, bottom red   # clear trailing
              Stop  = top red, bottom red

            # before the pattern
            pattern p(a, b)   # on the pattern line
              # before the first rule
              when a is occupied -> Stop   # trailing rule
              # before the group
              when b is Stop   # trailing group
                # inside the group
                when a is clear -> Approach
                #
                otherwise -> Clear   # last of group
              otherwise -> Clear

            # before the table
            table t(a, b)   # on the table line
              a | b | aspect   # on the header row
              # before row one
              x | - | Stop   # row one trailing
              - | y | Clear
              # after the last row, rides to the end

            # at the very end
            """;

        var formatted = AssertRoundTrips(text);

        foreach (var comment in new[] { "top of the file", "about the book", "before stop", "before aspects", "on the aspects line", "before clear",
                     "clear trailing", "before the pattern", "on the pattern line", "before the first rule", "trailing rule", "before the group",
                     "trailing group", "inside the group", "last of group", "before the table", "on the table line", "on the header row",
                     "before row one", "row one trailing", "after the last row", "at the very end" })
            Assert.That(formatted, Does.Contain("# " + comment), comment);
    }

    [Test]
    public void Format_PutsCommentsBackWhereTheyWereAttached()
    {
        var book = ParseClean("book \"T\"\npattern p(a)\n  # lead\n  when a is x -> Stop   # trail\n  otherwise -> Clear\n# end\n");

        var reparsed = ParseClean(RuleBookFormatter.Format(book));

        var rule = reparsed.Patterns[0].Body[0];
        Assert.That(rule.Trivia.Leading, Is.EqualTo(new[] { "lead" }));
        Assert.That(rule.Trivia.Trailing, Is.EqualTo("trail"));
        Assert.That(reparsed.EndComments, Is.EqualTo(new[] { "end" }));
    }

    [Test]
    public void Format_TablePatternStaysTable()
    {
        var formatted = RuleBookFormatter.Format(ParseClean(FixtureText("table-forms.rules")));

        Assert.That(formatted, Does.Contain("table turnout-signal(next, turnout, diverging, nextSignal, divSignal)"));
        Assert.That(formatted, Does.Not.Contain("pattern "));
        Assert.That(formatted, Does.Not.Contain("when "));
        Assert.That(ParseClean(formatted).Patterns.Single().Form, Is.EqualTo(PatternForm.Table));
    }

    [Test]
    public void Format_TextPatternStaysText()
    {
        var formatted = RuleBookFormatter.Format(ParseClean(FixtureText("placeholder-ucor.rules")));

        Assert.That(formatted, Does.Contain("pattern block-signal(next, nextSignal)"));
        Assert.That(formatted, Does.Not.Contain("table "));
    }

    [Test]
    public void Format_AlignsAspectsAndTableColumns()
    {
        var formatted = RuleBookFormatter.Format(ParseClean(FixtureText("table-forms.rules")));
        var lines = formatted.Split('\n');

        var equals = lines.Where(l => l.StartsWith("  ") && l.Contains(" = top ")).Select(l => l.IndexOf('=')).Distinct().ToList();
        Assert.That(equals, Has.Count.EqualTo(1), "the = of each aspect is in one column");

        var tableRows = lines.SkipWhile(l => !l.StartsWith("table ")).Skip(1).Where(l => l.Contains(" | ")).ToList();
        Assert.That(tableRows, Has.Count.EqualTo(8));
        var bars = tableRows.Select(l => string.Join(",", Enumerable.Range(0, l.Length).Where(i => l[i] == '|'))).Distinct().ToList();
        Assert.That(bars, Has.Count.EqualTo(1), "the | of each row is in the same columns");
        Assert.That(tableRows[0], Does.StartWith("  turnout | next     | diverging |"));
    }

    [Test]
    public void Format_AlignsRuleArrowsInABlock()
    {
        var formatted = RuleBookFormatter.Format(ParseClean(FixtureText("placeholder-ucor.rules")));

        var block = formatted.Split('\n').SkipWhile(l => !l.StartsWith("pattern block-signal")).Skip(1).TakeWhile(l => l.StartsWith("  ")).ToList();
        Assert.That(block.Select(l => l.IndexOf("->", StringComparison.Ordinal)).Distinct().Count(), Is.EqualTo(1));
    }

    [Test]
    public void RoundTrip_LampsAndAspectNames()
    {
        var formatted = AssertRoundTrips("""
            book "T"
            aspects
              Odd                = top red + flashing yellow, bottom green
              "and"              = top lunar
              "Fast / Slow"      = top white, middle flashing red + yellow
              "a, b"             = top red
              Plain              = top green
            """);

        Assert.That(formatted, Does.Contain("top red + flashing yellow, bottom green"));
        Assert.That(formatted, Does.Contain("and         = top lunar"), "a definition needs no quotes for 'and'");
        Assert.That(formatted, Does.Contain("\"a, b\""));
        Assert.That(formatted, Does.Contain("Plain"));
        Assert.That(formatted, Does.Not.Contain("\"Plain\""));
    }

    [Test]
    public void RoundTrip_QuotesAspectNamesOnlyWhenNeeded()
    {
        var formatted = AssertRoundTrips("""
            book "T"
            aspects
              "Medium to Clear" = top red
              "x or y" = top red
              "p -> q" = top red
              "hash # name" = top red
            pattern p(s, b)
              when s is "Medium to Clear" or "x or y" or Stop -> "p -> q"
              when s is not "not" and b is occupied -> "hash # name"
              when s is "Fast  slow" -> Stop
              otherwise -> Medium to Clear
            """);

        Assert.That(formatted, Does.Contain("when s is Medium to Clear or \"x or y\" or Stop -> \"p -> q\""));
        Assert.That(formatted, Does.Contain("s is not \"not\" and b is occupied"));
        Assert.That(formatted, Does.Contain("-> Medium to Clear"));
        Assert.That(formatted, Does.Contain("  Medium to Clear = top red"), "defined bare");
        Assert.That(formatted, Does.Contain("  x or y          = top red"), "a definition needs no quotes for 'or'");
    }

    [Test]
    public void RoundTrip_AspectNameContainingIs_IsQuotedInConditions()
    {
        var formatted = AssertRoundTrips("""
            book "T"
            aspects
              "Track is Clear" = top green
              Stop = top red
            pattern p(s, b)
              when s is Stop or "Track is Clear" -> Stop
              when b is occupied -> Stop
              otherwise -> Track is Clear
            table q(s)
              s                | aspect
              "Track IS Clear" | Stop
              -                | Track is Clear
            """);

        Assert.That(formatted, Does.Contain("when s is Stop or \"Track is Clear\" -> Stop"));
        Assert.That(formatted, Does.Contain("\"Track IS Clear\" | Stop"));
    }

    [Test]
    public void RoundTrip_ConditionStructure()
    {
        var formatted = Squash(AssertRoundTrips("""
            book "T"
            pattern p(a, b, c)
              when a is x or (b is y and c is z) -> Stop
              when (a is x or b is y) and c is z -> Stop
              when a is x and (b is y and c is z) -> Stop
              when a is x or (b is y or c is z) -> Stop
              when a is x or b is y or c is z -> Stop
              when not (a is x or b is y) -> Stop
              when not not a is x -> Stop
              when not a is not x and b is y or z -> Stop
              when (a is x) -> Stop
              when (a is x or b is y)
                when c is z -> Stop
                otherwise -> Clear
            """));

        Assert.That(formatted, Does.Contain("when a is x or b is y and c is z -> Stop"));
        Assert.That(formatted, Does.Contain("when (a is x or b is y) and c is z -> Stop"));
        Assert.That(formatted, Does.Contain("when a is x and (b is y and c is z) -> Stop"));
        Assert.That(formatted, Does.Contain("when a is x or (b is y or c is z) -> Stop"));
        Assert.That(formatted, Does.Contain("when a is x or b is y or c is z -> Stop"));
        Assert.That(formatted, Does.Contain("when not (a is x or b is y) -> Stop"));
        Assert.That(formatted, Does.Contain("when not not a is x -> Stop"));
        Assert.That(formatted, Does.Contain("when a is x or b is y\n"), "the group condition has no arrow");
    }

    [Test]
    public void RoundTrip_TableCells()
    {
        var formatted = AssertRoundTrips("""
            book "T"
            table t(a, b, c)
              c      | a        | aspect
              -      | -        | Clear
              x      | !y/z     | Stop
              -      | p/q      | Approach
              "a/b"  | "!x"     | "-"
              Medium | -        | Medium to Clear
              -      | !"-"     | Stop
            """);

        Assert.That(formatted, Does.Contain("!y/z"));
        Assert.That(formatted, Does.Contain("p/q"));
        Assert.That(formatted, Does.Contain("\"a/b\""));
        Assert.That(formatted, Does.Contain("\"!x\""));
        Assert.That(formatted, Does.Contain("!\"-\""));
    }

    [Test]
    public void RoundTrip_TableColumnsFollowTheRows()
    {
        // Columns come out in slot order when every row agrees with it, otherwise in the order the rows use.
        var reordered = AssertRoundTrips("book \"T\"\ntable t(a, b, c)\n  c | a | aspect\n  x | y | Stop\n");
        Assert.That(reordered, Does.Contain("  b | c | a | aspect"), "c must stay before a, so a is pushed after c");

        var inOrder = AssertRoundTrips("book \"T\"\ntable t(a, b, c)\n  a | c | aspect\n  x | y | Stop\n");
        Assert.That(inOrder, Does.Contain("  a | b | c | aspect"));

        var unused = AssertRoundTrips("book \"T\"\ntable t(a, b, c)\n  a | aspect\n  x | Stop\n");
        Assert.That(unused, Does.Contain("a | b | c | aspect"));
    }

    [Test]
    public void RoundTrip_DeclaredSlotKinds()
    {
        var formatted = AssertRoundTrips(
            "book \"T\"\n" +
            "pattern p(next:BLOCK, turnout, s : Signal)\n  when next is clear -> Stop\n" +
            "table t(a, t: turnout)\n  t | aspect\n  normal | Stop\n");

        Assert.That(formatted, Does.Contain("pattern p(next: block, turnout, s: signal)\n"));
        Assert.That(formatted, Does.Contain("table t(a, t: turnout)\n"));
    }

    [Test]
    public void RoundTrip_AspectNameWithColon_IsQuoted()
    {
        var formatted = AssertRoundTrips("book \"T\"\naspects\n  \"Stop: hard\" = top red\npattern p(s)\n  when s is \"a:b\" -> \"Stop: hard\"\n");

        Assert.That(formatted, Does.Contain("\"Stop: hard\" = top red"));
        Assert.That(formatted, Does.Contain("when s is \"a:b\" -> \"Stop: hard\""));
    }

    [Test]
    public void RoundTrip_TextWithNoBodyAndTableWithNoRows()
    {
        AssertRoundTrips("book \"T\"\ntable t(a)\n  # about the columns\n  a | aspect\npattern p()\n");
    }

    [Test]
    public void RoundTrip_HeaderStringsWithSpecialCharacters()
    {
        var formatted = AssertRoundTrips("book \"My # book (v2)\"\nextends \"Other, = book\"\nsource \"Owner's – notes # not a comment\"\nstop \"Stop\"\n");

        Assert.That(formatted, Does.Contain("book \"My # book (v2)\""));
    }

    [Test]
    public void RoundTrip_BookWithNoAspectsOrPatterns()
    {
        var formatted = AssertRoundTrips("# lead\nbook \"Empty\"\n# end\n");

        Assert.That(formatted, Does.Not.Contain("aspects"));
    }

    [Test]
    public void Format_UsesTwoSpaceIndentAndLf()
    {
        var formatted = RuleBookFormatter.Format(ParseClean(FixtureText("placeholder-ucor.rules")));

        Assert.That(formatted, Does.Not.Contain("\t"));
        Assert.That(formatted, Does.Contain("\n    when next is occupied"));
        Assert.That(formatted, Does.Contain("\n  when turnout is thrown\n"));
    }

    [TestCase("name")]
    [TestCase("extends")]
    [TestCase("source")]
    [TestCase("stop")]
    public void Format_QuoteInHeaderString_Throws(string which)
    {
        var book = new RuleBook(which == "name" ? "a\"b" : "ok", which == "extends" ? "a\"b" : null, which == "source" ? "a\"b" : null,
            which == "stop" ? "a\"b" : null, [], [], new Trivia([], null), new SourceSpan("t", 1, 1), []);

        Assert.That(() => RuleBookFormatter.Format(book), Throws.TypeOf<ArgumentException>());
    }

    [Test]
    public void Format_QuoteInAspectName_Throws()
    {
        var book = ParseClean("book \"T\"\naspects\n  Clear = top green\n");
        var bad = book with { Aspects = [book.Aspects[0] with { Name = "Say \"hi\"" }] };

        Assert.That(() => RuleBookFormatter.Format(bad), Throws.TypeOf<ArgumentException>());
    }

    [Test]
    public void Format_TableRowThatIsNotARow_Throws()
    {
        var book = ParseClean("book \"T\"\ntable t(a, b)\n  a | b | aspect\n  x | y | Stop\n");
        var table = book.Patterns[0];
        var row = (WhenRule)table.Body[0];
        var span = row.Span;
        var notARow = row with { When = new OrCondition(new IsCondition("a", ["x"], false, span), new IsCondition("b", ["y"], false, span), span) };
        var bad = book with { Patterns = [table with { Body = [notARow] }] };

        Assert.That(() => RuleBookFormatter.Format(bad), Throws.TypeOf<InvalidOperationException>());
    }

    // ------------------------------------------------------------ comparing books ignoring source spans

    /// <summary>A canonical text of everything in a book except <see cref="SourceSpan"/>s; equal dumps mean equal books.</summary>
    private static string Dump(RuleBook book)
    {
        var sb = new StringBuilder();
        sb.Append($"book {Q(book.Name)} extends {Q(book.Extends)} source {Q(book.Source)} stop {Q(book.Stop)}\n");
        sb.Append($"trivia {Dump(book.Trivia)} end [{string.Join("|", book.EndComments.Select(Q))}]\n");
        foreach (var a in book.Aspects)
            sb.Append($"aspect {Q(a.Name)} {Dump(a.Trivia)} heads [{string.Join(", ", a.Heads.Select(h => $"{Q(h.Head)}:{string.Join("+", h.Lamps.Select(l => $"{l.Mode} {l.Colour}"))}"))}]\n");
        foreach (var p in book.Patterns)
        {
            sb.Append($"pattern {Q(p.Name)} {p.Form} ({string.Join(",", p.Slots.Select(Q))}) {Dump(p.Trivia)}");
            sb.Append(p.DeclaredKinds == null ? " undeclared\n" : $" kinds [{string.Join(",", p.DeclaredKinds.Select(k => $"{k.Key}:{k.Value}"))}]\n");
            Dump(sb, p.Body, 1);
        }

        return sb.ToString();
    }

    private static void Dump(StringBuilder sb, IReadOnlyList<RuleNode> nodes, int depth)
    {
        var pad = new string(' ', depth * 2);
        foreach (var node in nodes)
            switch (node)
            {
                case WhenRule r: sb.Append($"{pad}when {Dump(r.When)} -> {Q(r.Aspect)} {Dump(r.Trivia)}\n"); break;
                case OtherwiseRule o: sb.Append($"{pad}otherwise -> {Q(o.Aspect)} {Dump(o.Trivia)}\n"); break;
                case WhenGroup g:
                    sb.Append($"{pad}group {Dump(g.When)} {Dump(g.Trivia)}\n");
                    Dump(sb, g.Body, depth + 1);
                    break;
                default: throw new InvalidOperationException(node.GetType().Name);
            }
    }

    private static string Dump(Condition c) => c switch
    {
        IsCondition i => $"(is {Q(i.Slot)} {(i.Negated ? "not " : "")}[{string.Join("|", i.Values.Select(Q))}])",
        AndCondition a => $"(and {Dump(a.Left)} {Dump(a.Right)})",
        OrCondition o => $"(or {Dump(o.Left)} {Dump(o.Right)})",
        NotCondition n => $"(not {Dump(n.Inner)})",
        _ => throw new InvalidOperationException(c.GetType().Name)
    };

    private static string Dump(Trivia t) => $"<{string.Join("|", t.Leading.Select(Q))}; {Q(t.Trailing)}>";

    private static string Q(string? s) => s == null ? "null" : "'" + s + "'";
}
