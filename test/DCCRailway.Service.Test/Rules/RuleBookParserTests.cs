using System.Text;
using System.Text.RegularExpressions;
using DCCRailway.Service.Rules;

namespace DCCRailway.Service.Test.Rules;

[TestFixture]
public class RuleBookParserTests
{
    private static string BookPath(string name) =>
        Path.Combine(TestContext.CurrentContext.TestDirectory, "Rules", "Books", name);

    private static RuleBookParseResult ParseFixture(string name) =>
        RuleBookParser.Parse(File.ReadAllText(BookPath(name)), name);

    private static RuleBook ParseClean(string text)
    {
        var result = RuleBookParser.Parse(text, "t.rules");
        Assert.That(result.Diagnostics, Is.Empty, string.Join("\n", result.Diagnostics));
        Assert.That(result.Book, Is.Not.Null);
        return result.Book!;
    }

    [TestCase("placeholder-ucor.rules", 6, 2)]
    [TestCase("my-layout.rules", 1, 1)]
    [TestCase("table-forms.rules", 5, 1)]
    public void ParsesEverySpecExample(string fixture, int aspects, int patterns)
    {
        var result = ParseFixture(fixture);

        Assert.That(result.Diagnostics, Is.Empty, string.Join("\n", result.Diagnostics));
        Assert.That(result.Book, Is.Not.Null);
        Assert.That(result.Book!.Aspects, Has.Count.EqualTo(aspects));
        Assert.That(result.Book.Patterns, Has.Count.EqualTo(patterns));
    }

    [Test]
    public void PatternAndTableHeaders_DeclareSlotKinds()
    {
        var book = ParseClean("book \"T\"\npattern p(next: block, turnout, s :SIGNAL)\n  when next is clear -> Stop\ntable t(a, b: Turnout)\n  b | aspect\n  normal | Stop\n");

        Assert.That(book.Patterns[0].Slots, Is.EqualTo(new[] { "next", "turnout", "s" }));
        Assert.That(book.Patterns[0].DeclaredKinds, Is.EqualTo(new Dictionary<string, SlotKind> { ["next"] = SlotKind.Block, ["s"] = SlotKind.Signal }));
        Assert.That(book.Patterns[1].Slots, Is.EqualTo(new[] { "a", "b" }));
        Assert.That(book.Patterns[1].DeclaredKinds, Is.EqualTo(new Dictionary<string, SlotKind> { ["b"] = SlotKind.Turnout }));
    }

    [Test]
    public void PatternHeader_WithNoDeclarations_HasNullDeclaredKinds() =>
        Assert.That(ParseClean("book \"T\"\npattern p(a)\n  when a is clear -> Stop\n").Patterns[0].DeclaredKinds, Is.Null);

    [TestCase("pattern p(a: sensor)\n", 2, 14)]
    [TestCase("pattern p(a:)\n", 2, 13)]
    [TestCase("table p(a: , b)\n", 2, 12)]
    public void PatternHeader_BadSlotKind_IsError(string header, int line, int col)
    {
        var result = RuleBookParser.Parse("book \"T\"\n" + header, "t.rules");

        Assert.That(result.Diagnostics.Select(d => d.ToString()), Is.EqualTo(new[]
        {
            $"t.rules:{line}:{col}: error: expected a slot kind after 'a:' (block, turnout or signal)"
        }));
    }

    [Test]
    public void BookHeader_IsParsed()
    {
        var book = ParseFixture("placeholder-ucor.rules").Book!;

        Assert.That(book.Name, Is.EqualTo("UCOR 1970s"));
        Assert.That(book.Extends, Is.Null);
        Assert.That(book.Source, Does.Contain("1962–1990"));
        Assert.That(book.Stop, Is.EqualTo("Stop"));
        Assert.That(book.Span, Is.EqualTo(new SourceSpan("placeholder-ucor.rules", 1, 1)));

        var layout = ParseFixture("my-layout.rules").Book!;
        Assert.That(layout.Extends, Is.EqualTo("UCOR 1970s"));
        Assert.That(layout.Stop, Is.Null);
    }

    [Test]
    public void Aspects_HaveHeadsLampsAndFlashing()
    {
        var book = ParseFixture("placeholder-ucor.rules").Book!;

        var mediumToClear = book.Aspects.Single(a => a.Name == "Medium to Clear");
        Assert.That(mediumToClear.Heads, Has.Count.EqualTo(2));
        Assert.That(mediumToClear.Heads[0], Is.EqualTo(new HeadLamps("top", [new LampSetting("red", LampMode.On)])).Using(HeadLampsComparer));
        Assert.That(mediumToClear.Heads[1].Lamps.Single(), Is.EqualTo(new LampSetting("green", LampMode.On)));

        var restricting = book.Aspects.Single(a => a.Name == "Restricting");
        Assert.That(restricting.Heads[1].Head, Is.EqualTo("bottom"));
        Assert.That(restricting.Heads[1].Lamps.Single(), Is.EqualTo(new LampSetting("red", LampMode.Flash)));
        Assert.That(restricting.Span.Line, Is.EqualTo(10));
    }

    private static readonly IEqualityComparer<HeadLamps> HeadLampsComparer = new HeadLampsEq();

    private sealed class HeadLampsEq : IEqualityComparer<HeadLamps>
    {
        public bool Equals(HeadLamps? x, HeadLamps? y) =>
            x!.Head == y!.Head && x.Lamps.SequenceEqual(y.Lamps);

        public int GetHashCode(HeadLamps obj) => obj.Head.GetHashCode();
    }

    [Test]
    public void Aspect_WithTwoLampsOnOneHead()
    {
        var book = ParseClean("book \"T\"\naspects\n  Odd = top red + flashing yellow, bottom green\n");

        var heads = book.Aspects.Single().Heads;
        Assert.That(heads[0].Lamps, Is.EqualTo(new[] { new LampSetting("red", LampMode.On), new LampSetting("yellow", LampMode.Flash) }));
        Assert.That(heads[1].Lamps.Single().Colour, Is.EqualTo("green"));
    }

    [Test]
    public void TurnoutSignal_Structure()
    {
        var book = ParseFixture("placeholder-ucor.rules").Book!;
        var pattern = book.Patterns.Single(p => p.Name == "turnout-signal");

        Assert.That(pattern.Form, Is.EqualTo(PatternForm.Text));
        Assert.That(pattern.Slots, Is.EqualTo(new[] { "next", "turnout", "diverging", "nextSignal", "divSignal" }));
        Assert.That(pattern.Span.Line, Is.EqualTo(18));
        Assert.That(pattern.Body, Has.Count.EqualTo(3));

        var first = pattern.Body[0] as WhenRule;
        Assert.That(first, Is.Not.Null);
        Assert.That(first!.Aspect, Is.EqualTo("Stop"));
        var cond = first.When as IsCondition;
        Assert.That(cond, Is.Not.Null);
        Assert.That(cond!.Slot, Is.EqualTo("turnout"));
        Assert.That(cond.Values, Is.EqualTo(new[] { "unknown" }));
        Assert.That(cond.Negated, Is.False);
        Assert.That(first.Span, Is.EqualTo(new SourceSpan("placeholder-ucor.rules", 19, 3)));

        var group = pattern.Body[1] as WhenGroup;
        Assert.That(group, Is.Not.Null);
        Assert.That(group!.Body, Has.Count.EqualTo(3));
        Assert.That(group.Span, Is.EqualTo(new SourceSpan("placeholder-ucor.rules", 20, 3)));
        Assert.That(group.Body[0].Span.Line, Is.EqualTo(21));
        Assert.That(group.Body[0].Span.Column, Is.EqualTo(5));
        Assert.That(group.Body[2], Is.TypeOf<OtherwiseRule>());
        Assert.That(((OtherwiseRule)group.Body[2]).Aspect, Is.EqualTo("Clear"));
        Assert.That(((WhenRule)group.Body[1]).Aspect, Is.EqualTo("Approach"));

        var thrown = (WhenGroup)pattern.Body[2];
        Assert.That(thrown.Span.Line, Is.EqualTo(24));
        Assert.That(((WhenRule)thrown.Body[1]).Aspect, Is.EqualTo("Medium to Approach"));
    }

    [Test]
    public void ValueList_IsOneCondition()
    {
        var book = ParseClean("book \"T\"\npattern p(nextSignal)\n  when nextSignal is Stop or Restricting -> Approach\n");

        var rule = (WhenRule)book.Patterns[0].Body[0];
        var cond = (IsCondition)rule.When;
        Assert.That(cond.Values, Is.EqualTo(new[] { "Stop", "Restricting" }));
        Assert.That(rule.Aspect, Is.EqualTo("Approach"));
    }

    [Test]
    public void ValueList_MultiWordAspectsAndConditionOr()
    {
        var book = ParseClean("book \"T\"\npattern p(s, b)\n  when s is Medium to Clear or Clear or b is occupied -> Stop\n");

        var or = (OrCondition)((WhenRule)book.Patterns[0].Body[0]).When;
        Assert.That(((IsCondition)or.Left).Values, Is.EqualTo(new[] { "Medium to Clear", "Clear" }));
        Assert.That(((IsCondition)or.Right).Slot, Is.EqualTo("b"));
    }

    [Test]
    public void IsNot_SetsNegated()
    {
        var book = ParseClean("book \"T\"\npattern p(a)\n  when a is not clear -> Stop\n");

        var cond = (IsCondition)((WhenRule)book.Patterns[0].Body[0]).When;
        Assert.That(cond.Negated, Is.True);
        Assert.That(cond.Values, Is.EqualTo(new[] { "clear" }));
    }

    [Test]
    public void Precedence_NotAndOr()
    {
        // not a is clear and b is occupied or c is thrown  =>  ((not a) and b) or c
        var book = ParseClean("book \"T\"\npattern p(a, b, c)\n  when not a is clear and b is occupied or c is thrown -> Stop\n");
        var when = ((WhenRule)book.Patterns[0].Body[0]).When;

        var or = (OrCondition)when;
        var and = (AndCondition)or.Left;
        var not = (NotCondition)and.Left;
        Assert.That(((IsCondition)not.Inner).Slot, Is.EqualTo("a"));
        Assert.That(((IsCondition)and.Right).Slot, Is.EqualTo("b"));
        Assert.That(((IsCondition)or.Right).Slot, Is.EqualTo("c"));

        // a or b and c  =>  a or (b and c)
        var book2 = ParseClean("book \"T\"\npattern p(a, b, c)\n  when a is clear or b is clear and c is clear -> Stop\n");
        var or2 = (OrCondition)((WhenRule)book2.Patterns[0].Body[0]).When;
        Assert.That(or2.Left, Is.TypeOf<IsCondition>());
        Assert.That(or2.Right, Is.TypeOf<AndCondition>());

        // parentheses override: (a or b) and c
        var book3 = ParseClean("book \"T\"\npattern p(a, b, c)\n  when (a is clear or b is clear) and c is clear -> Stop\n");
        var and3 = (AndCondition)((WhenRule)book3.Patterns[0].Body[0]).When;
        Assert.That(and3.Left, Is.TypeOf<OrCondition>());

        // not over a parenthesised group
        var book4 = ParseClean("book \"T\"\npattern p(a, b)\n  when not (a is clear or b is clear) -> Stop\n");
        var not4 = (NotCondition)((WhenRule)book4.Patterns[0].Body[0]).When;
        Assert.That(not4.Inner, Is.TypeOf<OrCondition>());
    }

    [Test]
    public void KeywordsAreCaseInsensitive_AndArrowsInterchangeable()
    {
        var book = ParseClean("BOOK \"T\"\nPattern p(a)\n  WHEN a IS clear → Stop\n  Otherwise -> Clear\n");

        Assert.That(book.Patterns[0].Body, Has.Count.EqualTo(2));
        Assert.That(((WhenRule)book.Patterns[0].Body[0]).Aspect, Is.EqualTo("Stop"));
        Assert.That(((OtherwiseRule)book.Patterns[0].Body[1]).Aspect, Is.EqualTo("Clear"));
    }

    [Test]
    public void Comments_AreKept()
    {
        const string text =
            "# the book\n" +
            "book \"T\"   # trailing on book\n" +
            "aspects\n" +
            "  # leading A\n" +
            "  Stop = top red, bottom red   # trailing A\n" +
            "# about p\n" +
            "# more about p\n" +
            "pattern p(a)   # trailing pattern\n" +
            "  # leading one\n" +
            "  # leading two\n" +
            "  when a is clear -> Stop   # trailing rule\n" +
            "  # group lead\n" +
            "  when a is occupied   # group trailing\n" +
            "    otherwise -> Stop\n" +
            "  otherwise -> Stop # in a # string \"#\"\n";
        var book = ParseClean(text);

        Assert.That(book.Trivia.Leading, Is.EqualTo(new[] { "the book", "trailing on book" }));
        Assert.That(book.Trivia.Trailing, Is.Null);

        var aspect = book.Aspects[0];
        Assert.That(aspect.Trivia.Leading, Is.EqualTo(new[] { "leading A" }));
        Assert.That(aspect.Trivia.Trailing, Is.EqualTo("trailing A"));

        var pattern = book.Patterns[0];
        Assert.That(pattern.Trivia.Leading, Is.EqualTo(new[] { "about p", "more about p" }));
        Assert.That(pattern.Trivia.Trailing, Is.EqualTo("trailing pattern"));

        var rule = pattern.Body[0];
        Assert.That(rule.Trivia.Leading, Is.EqualTo(new[] { "leading one", "leading two" }));
        Assert.That(rule.Trivia.Trailing, Is.EqualTo("trailing rule"));

        var group = (WhenGroup)pattern.Body[1];
        Assert.That(group.Trivia.Leading, Is.EqualTo(new[] { "group lead" }));
        Assert.That(group.Trivia.Trailing, Is.EqualTo("group trailing"));
        Assert.That(group.Body[0].Trivia.Leading, Is.Empty);
        Assert.That(group.Body[0].Trivia.Trailing, Is.Null);

        Assert.That(pattern.Body[2].Trivia.Trailing, Is.EqualTo("in a # string \"#\""));
    }

    [Test]
    public void Comments_NoneAreLost()
    {
        const string text =
            "# c1 before book\n" +
            "book \"T\"   # c2\n" +
            "# c3\n" +
            "extends \"U\"   # c4\n" +
            "source \"s\"   # c5\n" +
            "# c6\n" +
            "stop \"Stop\"   # c7\n" +
            "# c8 before aspects\n" +
            "aspects   # c9 on aspects line\n" +
            "  # c10\n" +
            "  Stop = top red   # c11\n" +
            "  # c12 between aspects\n" +
            "  Clear = top green\n" +
            "# c13\n" +
            "pattern p(a)   # c14\n" +
            "  # c15\n" +
            "  when a is clear -> Stop   # c16\n" +
            "  # c17 between rules\n" +
            "  when a is occupied   # c18\n" +
            "    # c19 in group\n" +
            "    when a is unknown -> Stop   # c20\n" +
            "    # c21\n" +
            "    otherwise -> Clear\n" +
            "  otherwise -> Stop\n" +
            "# c22 at end\n" +
            "\n" +
            "# c23 at end\n";
        var book = ParseClean(text);

        var found = new List<string>();
        void Add(Trivia t) { found.AddRange(t.Leading); if (t.Trailing != null) found.Add(t.Trailing); }
        void Nodes(IReadOnlyList<RuleNode> nodes)
        {
            foreach (var n in nodes)
            {
                Add(n.Trivia);
                if (n is WhenGroup g) Nodes(g.Body);
            }
        }

        Add(book.Trivia);
        found.AddRange(book.EndComments);
        foreach (var a in book.Aspects) Add(a.Trivia);
        foreach (var p in book.Patterns) { Add(p.Trivia); Nodes(p.Body); }

        var expected = Regex.Matches(text, "# ?([^\n]*)").Select(m => m.Groups[1].Value.Trim()).ToList();
        Assert.That(found, Is.EquivalentTo(expected));
        Assert.That(book.EndComments, Is.EqualTo(new[] { "c22 at end", "c23 at end" }));
        Assert.That(book.Aspects[0].Trivia.Leading, Is.EqualTo(new[] { "c9 on aspects line", "c10" }));
    }

    [Test]
    public void HashInsideQuotes_IsNotAComment()
    {
        var book = ParseClean("book \"T # 1\"   # real comment\n");

        Assert.That(book.Name, Is.EqualTo("T # 1"));
        Assert.That(book.Trivia.Leading, Is.EqualTo(new[] { "real comment" }));
    }

    [Test]
    public void CrLfAndTabs_ParseSameAsLfAndSpaces()
    {
        var lf = File.ReadAllText(BookPath("placeholder-ucor.rules")).Replace("\r\n", "\n");
        var crlfTabs = Regex.Replace(lf, "(?m)^( {2})+", m => new string('\t', m.Length / 2)).Replace("\n", "\r\n");
        Assert.That(crlfTabs, Does.Contain("\r\n\t\twhen next is occupied"));

        var a = RuleBookParser.Parse(lf, "a");
        var b = RuleBookParser.Parse(crlfTabs, "a");

        Assert.That(b.Diagnostics, Is.Empty, string.Join("\n", b.Diagnostics));
        Assert.That(Dump(b.Book!), Is.EqualTo(Dump(a.Book!)));
    }

    [Test]
    public void MixedTabsAndSpaces_OneErrorAtFirstMixedLine()
    {
        const string text =
            "book \"T\"\n" +
            "pattern p(a)\n" +
            "\twhen a is clear -> Stop\n" +
            "  when a is occupied -> Stop\n" +     // line 4: spaces in a tab-indented file
            "\twhen a is thrown -> Stop\n" +
            "    otherwise -> Stop\n";               // line 6: second mix, not reported again
        var result = RuleBookParser.Parse(text, "t.rules");

        var mixed = result.Diagnostics.Where(d => d.Message.Contains("tabs and spaces")).ToList();
        Assert.That(mixed, Has.Count.EqualTo(1));
        Assert.That(mixed[0].At.Line, Is.EqualTo(4));
        Assert.That(mixed[0].At.Column, Is.EqualTo(1));
        Assert.That(mixed[0].Severity, Is.EqualTo(DiagnosticSeverity.Error));
        Assert.That(result.Diagnostics, Has.Count.EqualTo(1));
        Assert.That(result.Book!.Patterns[0].Body.OfType<WhenRule>().Count(), Is.EqualTo(3), "mixed lines still parse");
        Assert.That(result.Book.Patterns[0].Body.OfType<OtherwiseRule>().Count(), Is.EqualTo(1));
    }

    private static List<Diagnostic> Errors(RuleBookParseResult r) =>
        r.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList();

    [Test]
    public void Errors_HaveLineAndColumn()
    {
        // a missing aspect after '->'
        var missing = RuleBookParser.Parse("book \"T\"\npattern p(a)\n  when a is clear ->\n", "t.rules");
        var missingError = missing.Diagnostics.Single(d => d.Severity == DiagnosticSeverity.Error);
        Assert.That(missingError.At, Is.EqualTo(new SourceSpan("t.rules", 3, 21)));
        Assert.That(missingError.Message, Does.Contain("aspect"));
        Assert.That(missingError.ToString(), Does.StartWith("t.rules:3:21: error: "));

        // an unknown keyword, at top level and inside a pattern
        var top = RuleBookParser.Parse("book \"T\"\nfrobnicate x\n", "t.rules");
        Assert.That(Errors(top).Single().At, Is.EqualTo(new SourceSpan("t.rules", 2, 1)));
        Assert.That(Errors(top).Single().Message, Does.Contain("unknown keyword 'frobnicate'"));

        var inner = RuleBookParser.Parse("book \"T\"\npattern p(a)\n  whenn a is clear -> Stop\n", "t.rules");
        Assert.That(Errors(inner).Single().At, Is.EqualTo(new SourceSpan("t.rules", 3, 3)));

        // a bad indent
        var indent = RuleBookParser.Parse("book \"T\"\npattern p(a)\n  when a is clear -> Stop\n   when a is occupied -> Stop\n", "t.rules");
        Assert.That(Errors(indent).Single().At, Is.EqualTo(new SourceSpan("t.rules", 4, 4)));
        Assert.That(Errors(indent).Single().Message, Does.Contain("indent"));

        // an unclosed (
        var paren = RuleBookParser.Parse("book \"T\"\npattern p(a)\n  when (a is clear -> Stop\n", "t.rules");
        Assert.That(Errors(paren).Single().At, Is.EqualTo(new SourceSpan("t.rules", 3, 8)));
        Assert.That(Errors(paren).Single().Message, Does.Contain("unclosed '('"));
    }

    [Test]
    public void Errors_RecoverAndKeepCollecting()
    {
        const string text =
            "book \"T\"\n" +
            "pattern p(a)\n" +
            "  when a is clear Stop\n" +          // line 3: missing '->'
            "  when a is occupied -> Stop\n" +
            "  when a is bogus ->\n" +            // line 5
            "  otherwise -> Clear\n" +            // still parsed
            "wibble\n";                           // line 7
        var result = RuleBookParser.Parse(text, "t.rules");

        Assert.That(Errors(result).Select(d => d.At.Line), Is.EqualTo(new[] { 3, 5, 7 }));
        Assert.That(result.Book!.Patterns[0].Body.OfType<OtherwiseRule>().Count(), Is.EqualTo(1));
    }

    [Test]
    public void ValueWords_MayStartWithABuiltInValue()
    {
        var book = ParseClean("book \"T\"\npattern p(s)\n  when s is Clear to Stop -> X\n  when s is Clear to Limited or Clear -> X\n");

        Assert.That(((IsCondition)((WhenRule)book.Patterns[0].Body[0]).When).Values, Is.EqualTo(new[] { "Clear to Stop" }));
        Assert.That(((IsCondition)((WhenRule)book.Patterns[0].Body[1]).When).Values, Is.EqualTo(new[] { "Clear to Limited", "Clear" }));
    }

    [Test]
    public void EmptyWhenGroup_IsAnError()
    {
        var result = RuleBookParser.Parse("book \"T\"\npattern p(s)\n  when s is Stop Approach\n  otherwise -> Clear\n", "t.rules");

        var error = Errors(result).Single();
        Assert.That(error.At, Is.EqualTo(new SourceSpan("t.rules", 3, 26)));
        Assert.That(error.Message, Does.Contain("expected '->' and an aspect, or indented rules"));
        Assert.That(result.Book!.Patterns[0].Body, Has.Count.EqualTo(1));
    }

    [Test]
    public void MalformedBookLine_StillGivesABook()
    {
        var result = RuleBookParser.Parse("book My layout\naspects\n  Stop = top red\n", "t.rules");

        Assert.That(result.Book, Is.Not.Null);
        Assert.That(result.Book!.Name, Is.EqualTo(""));
        Assert.That(result.Book.Span, Is.EqualTo(new SourceSpan("t.rules", 1, 1)));
        Assert.That(result.Book.Aspects, Has.Count.EqualTo(1));
        Assert.That(Errors(result).Single().Message, Does.Contain("quoted name"));
        Assert.That(result.Diagnostics.Any(d => d.Message.Contains("missing 'book'")), Is.False);
    }

    [Test]
    public void QuotedAspectNames_WorkEverywhere()
    {
        var book = ParseClean(
            "book \"T\"\n" +
            "aspects\n" +
            "  \"Stop and Proceed\" = top red\n" +
            "pattern p(s)\n" +
            "  when s is \"Stop and Proceed\" or Stop -> \"Stop and Proceed\"\n" +
            "  when s is \"Stop or Go\" -> Stop\n");

        Assert.That(book.Aspects.Single().Name, Is.EqualTo("Stop and Proceed"));
        var rule = (WhenRule)book.Patterns[0].Body[0];
        Assert.That(((IsCondition)rule.When).Values, Is.EqualTo(new[] { "Stop and Proceed", "Stop" }));
        Assert.That(rule.Aspect, Is.EqualTo("Stop and Proceed"));
        Assert.That(((IsCondition)((WhenRule)book.Patterns[0].Body[1]).When).Values, Is.EqualTo(new[] { "Stop or Go" }));
    }

    [Test]
    public void MissingBookLine_GivesNullBookAndError()
    {
        var result = RuleBookParser.Parse("aspects\n  Stop = top red\n", "t.rules");

        Assert.That(result.Book, Is.Null);
        Assert.That(result.Diagnostics.Any(d => d.Message.Contains("book")), Is.True);
    }

    [Test]
    public void BadLamp_IsReportedAtItsColumn()
    {
        var result = RuleBookParser.Parse("book \"T\"\naspects\n  Stop = top purple\n", "t.rules");

        Assert.That(result.Diagnostics.Single().At, Is.EqualTo(new SourceSpan("t.rules", 3, 14)));
        Assert.That(result.Diagnostics.Single().Message, Does.Contain("purple"));
    }

    [Test]
    public void NeverThrows_OnGarbage()
    {
        string[] tokens =
        [
            "book", "extends", "source", "stop", "aspects", "pattern", "table", "when", "otherwise", "is", "and", "or",
            "not", "unknown", "->", "→", "(", ")", ",", "=", "+", "|", "\"", "\"x y\"", "#", "# c", "top", "bottom",
            "red", "flashing", "green", "Stop", "Medium to Clear", "p(a, b)", "next", "occupied", "-", "!", "/", "@",
            "é", "\0", "\t", "\r", "\r\n", "\n", "\n  ", "\n    ", "\n\t", "   ", "{", "}", "﻿"
        ];
        var random = new Random(20261208);

        for (var i = 0; i < 1000; i++)
        {
            var sb = new StringBuilder();
            var count = random.Next(1, 40);
            for (var t = 0; t < count; t++)
            {
                sb.Append(tokens[random.Next(tokens.Length)]);
                if (random.Next(3) > 0) sb.Append(' ');
            }

            var text = sb.ToString();
            RuleBookParseResult? result = null;
            Assert.DoesNotThrow(() => result = RuleBookParser.Parse(text, "fuzz.rules"), $"input #{i}: {text}");
            Assert.That(result!.Diagnostics.Any(d => d.Message.Contains("internal parser error")), Is.False, $"input #{i}: {text}");
        }
    }

    [Test]
    public void NeverThrows_OnDeepNesting()
    {
        var parens = "book \"T\"\npattern p(a)\n  when " + new string('(', 5000) + "a is clear -> Stop\n";
        var groups = new StringBuilder("book \"T\"\npattern p(a)\n");
        for (var i = 1; i <= 2000; i++) groups.Append(new string(' ', i)).Append("when a is clear\n");

        Assert.DoesNotThrow(() => RuleBookParser.Parse(parens, "t"));
        Assert.DoesNotThrow(() => RuleBookParser.Parse(groups.ToString(), "t"));
        Assert.DoesNotThrow(() => RuleBookParser.Parse("", "t"));
        Assert.That(RuleBookParser.Parse("", "t").Book, Is.Null);
    }

    // ---- structural dump, ignoring spans ----

    private static string Dump(RuleBook b)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"book {b.Name}|{b.Extends}|{b.Source}|{b.Stop}|{DumpTrivia(b.Trivia)}");
        foreach (var a in b.Aspects)
            sb.AppendLine($"aspect {a.Name}: " + string.Join(", ", a.Heads.Select(h => h.Head + " " + string.Join("+", h.Lamps.Select(l => l.Mode + ":" + l.Colour)))) + DumpTrivia(a.Trivia));
        foreach (var p in b.Patterns)
        {
            sb.AppendLine($"pattern {p.Name}({string.Join(",", p.Slots.Select(s => p.DeclaredKinds != null && p.DeclaredKinds.TryGetValue(s, out var k) ? $"{s}:{k}" : s))}) {p.Form} {DumpTrivia(p.Trivia)}");
            DumpNodes(sb, p.Body, 1);
        }

        return sb.ToString();
    }

    private static void DumpNodes(StringBuilder sb, IReadOnlyList<RuleNode> nodes, int depth)
    {
        var pad = new string(' ', depth * 2);
        foreach (var n in nodes)
            switch (n)
            {
                case WhenRule r: sb.AppendLine($"{pad}when {DumpCond(r.When)} -> {r.Aspect} {DumpTrivia(r.Trivia)}"); break;
                case WhenGroup g:
                    sb.AppendLine($"{pad}group {DumpCond(g.When)} {DumpTrivia(g.Trivia)}");
                    DumpNodes(sb, g.Body, depth + 1);
                    break;
                case OtherwiseRule o: sb.AppendLine($"{pad}otherwise -> {o.Aspect} {DumpTrivia(o.Trivia)}"); break;
            }
    }

    private static string DumpCond(Condition c) => c switch
    {
        IsCondition i => $"({i.Slot} is{(i.Negated ? " not" : "")} {string.Join("|", i.Values)})",
        AndCondition a => $"and({DumpCond(a.Left)},{DumpCond(a.Right)})",
        OrCondition o => $"or({DumpCond(o.Left)},{DumpCond(o.Right)})",
        NotCondition n => $"not({DumpCond(n.Inner)})",
        _ => "?"
    };

    private static string DumpTrivia(Trivia t) => $"[{string.Join("/", t.Leading)}]{t.Trailing}";

    // ---------------------------------------------------------------- table form

    [Test]
    public void Table_TurnoutSignal_EquivalentToText()
    {
        var text = ParseFixture("placeholder-ucor.rules").Book!.Patterns.Single(p => p.Name == "turnout-signal");
        var table = ParseFixture("table-forms.rules").Book!.Patterns.Single(p => p.Name == "turnout-signal");

        Assert.That(table.Form, Is.EqualTo(PatternForm.Table));
        Assert.That(table.Slots, Is.EqualTo(text.Slots));
        Assert.That(table.Body, Has.Count.EqualTo(7));

        var load = RuleLibrary.FromTexts([
            ("placeholder-ucor.rules", File.ReadAllText(BookPath("placeholder-ucor.rules"))),
            ("table-forms.rules", File.ReadAllText(BookPath("table-forms.rules")))]);
        Assert.That(load.Diagnostics, Is.Empty, string.Join("\n", load.Diagnostics));
        Assert.That(load.Library.TryGetBook("UCOR 1970s", out var textBook), Is.True);
        Assert.That(load.Library.TryGetBook("Table forms", out var tableBook), Is.True);
        var textPattern = textBook.Patterns["turnout-signal"];
        var tablePattern = tableBook.Patterns["turnout-signal"];
        Assert.That(tablePattern.Slots, Is.EqualTo(textPattern.Slots));

        string[] blocks = ["clear", "occupied", "unknown"];
        string[] turnouts = ["normal", "thrown", "unknown"];
        string[] signals = ["Stop", "Approach", "Clear", "unknown"];      // unknown = never set (null)
        var checkedCount = 0;
        foreach (var t in turnouts)
        foreach (var n in blocks)
        foreach (var d in blocks)
        foreach (var ns in signals)
        foreach (var ds in signals)
        {
            var values = new Dictionary<string, string>
                { ["turnout"] = t, ["next"] = n, ["diverging"] = d, ["nextSignal"] = ns, ["divSignal"] = ds };
            SlotValue Slot(string slot) =>
                new(textPattern.Slots[slot], values[slot] == "unknown" ? null : values[slot]);
            var expected = RuleEvaluator.Evaluate(textPattern, textBook, Slot);
            Assert.That(expected.Rule, Is.Not.Null);
            Assert.That(RuleEvaluator.Evaluate(tablePattern, tableBook, Slot).Aspect, Is.EqualTo(expected.Aspect),
                $"turnout={t} next={n} diverging={d} nextSignal={ns} divSignal={ds}");
            checkedCount++;
        }

        Assert.That(checkedCount, Is.EqualTo(3 * 3 * 3 * 4 * 4));
    }

    [Test]
    public void Table_Rows_BecomeWhenRulesWithSpans()
    {
        var table = ParseFixture("table-forms.rules").Book!.Patterns.Single(p => p.Name == "turnout-signal");

        var first = (WhenRule)table.Body[0];
        Assert.That(first.Aspect, Is.EqualTo("Stop"));
        Assert.That(first.When, Is.TypeOf<IsCondition>());
        Assert.That(first.Span, Is.EqualTo(new SourceSpan("table-forms.rules", 13, 3)));

        var second = (WhenRule)table.Body[1];
        var and = (AndCondition)second.When;
        Assert.That(DumpCond(and), Is.EqualTo("and((turnout is normal),(next is occupied))"));
        Assert.That(((WhenRule)table.Body[6]).Aspect, Is.EqualTo("Medium to Clear"));
    }

    [Test]
    public void Table_Cells_AlternativesNegationAndQuotes()
    {
        var book = ParseClean("book \"T\"\ntable p(a, b, c)\n  a      | b          | c   | aspect\n  x/y    | !z         | \"p/q\"/r | \"Odd/Aspect\"\n  !\"n o\" | Medium to Clear | - | Stop\n");

        var rules = book.Patterns[0].Body;
        Assert.That(DumpCond(((WhenRule)rules[0]).When), Is.EqualTo("and(and((a is x|y),(b is not z)),(c is p/q|r))"));
        Assert.That(((WhenRule)rules[0]).Aspect, Is.EqualTo("Odd/Aspect"));
        Assert.That(DumpCond(((WhenRule)rules[1]).When), Is.EqualTo("and((a is not n o),(b is Medium to Clear))"));
    }

    [Test]
    public void Table_AllDashRow_IsOtherwise()
    {
        var book = ParseClean("book \"T\"\ntable p(a, b)\n  a | b | aspect\n  x | - | Stop\n  - | - | Clear\n");

        var body = book.Patterns[0].Body;
        Assert.That(body[0], Is.TypeOf<WhenRule>());
        Assert.That(body[1], Is.TypeOf<OtherwiseRule>());
        Assert.That(((OtherwiseRule)body[1]).Aspect, Is.EqualTo("Clear"));
        Assert.That(body[1].Span, Is.EqualTo(new SourceSpan("t.rules", 5, 3)));
    }

    [Test]
    public void Table_NotEveryTableSlotNeedsAColumn()
    {
        var book = ParseClean("book \"T\"\ntable p(a, b, c)\n  c | aspect\n  x | Stop\n");

        Assert.That(DumpCond(((WhenRule)book.Patterns[0].Body[0]).When), Is.EqualTo("(c is x)"));
    }

    [Test]
    public void Table_KeepsEveryComment()
    {
        var book = ParseClean(
            "book \"T\"\n" +                         // 1
            "table p(a)    # on table\n" +             // 2
            "  # above header\n" +                     // 3
            "  a | aspect   # on header\n" +           // 4
            "  # above row one\n" +                    // 5
            "  x | Stop     # on row one\n" +          // 6
            "\n" +                                     // 7
            "  # above row two\n" +                    // 8
            "  - | Clear\n" +                          // 9
            "  # after last row\n");                   // 10

        var p = book.Patterns[0];
        Assert.That(p.Trivia.Trailing, Is.EqualTo("on table"));
        Assert.That(p.Body[0].Trivia.Leading, Is.EqualTo(new[] { "above header", "on header", "above row one" }));
        Assert.That(p.Body[0].Trivia.Trailing, Is.EqualTo("on row one"));
        Assert.That(p.Body[1].Trivia.Leading, Is.EqualTo(new[] { "above row two" }));
        Assert.That(p.Body[1].Trivia.Trailing, Is.Null);
        Assert.That(book.EndComments, Is.EqualTo(new[] { "after last row" }));
    }

    [Test]
    public void Table_Errors()
    {
        // a column that isn't a slot
        var r = RuleBookParser.Parse("book \"T\"\ntable p(a)\n  a | zzz | aspect\n  x | y | Stop\n", "t.rules");
        Assert.That(r.Diagnostics.Select(d => d.ToString()),
            Is.EqualTo(new[] { "t.rules:3:7: error: 'zzz' is not a slot of 'p' (slots: a)" }));

        // a row with the wrong number of cells: too few, then too many
        r = RuleBookParser.Parse("book \"T\"\ntable p(a, b)\n  a | b | aspect\n  x | Stop\n  x | y | Stop | extra\n  y | y | Clear\n", "t.rules");
        Assert.That(r.Diagnostics.Select(d => d.ToString()), Is.EqualTo(new[]
        {
            "t.rules:4:11: error: this row has 2 cells but the header has 3 columns",
            "t.rules:5:16: error: this row has 4 cells but the header has 3 columns",
        }));
        Assert.That(r.Book!.Patterns[0].Body, Has.Count.EqualTo(1)); // the good row survives

        // no aspect column
        r = RuleBookParser.Parse("book \"T\"\ntable p(a)\n  a\n  x\n", "t.rules");
        Assert.That(r.Diagnostics.Select(d => d.ToString()),
            Is.EqualTo(new[] { "t.rules:3:3: error: the header row must end with an 'aspect' column" }));
    }

    [Test]
    public void Table_MoreErrors()
    {
        var r = RuleBookParser.Parse("book \"T\"\ntable p(a)\n", "t.rules");
        Assert.That(r.Diagnostics.Select(d => d.ToString()),
            Is.EqualTo(new[] { "t.rules:2:1: error: table 'p' needs a header row ending in 'aspect'" }));

        r = RuleBookParser.Parse("book \"T\"\ntable p(a)\n  aspect | a\n  Stop | x\n", "t.rules");
        Assert.That(r.Diagnostics.Select(d => d.ToString()),
            Is.EqualTo(new[] { "t.rules:3:3: error: the 'aspect' column must be the last one" }));

        r = RuleBookParser.Parse("book \"T\"\ntable p(a)\n  a | a | aspect\n  x | y | Stop\n", "t.rules");
        Assert.That(r.Diagnostics.Select(d => d.ToString()),
            Is.EqualTo(new[] { "t.rules:3:7: error: column 'a' appears twice" }));

        r = RuleBookParser.Parse("book \"T\"\ntable p(a)\n  a | aspect\n  x/ | Stop\n  |  | Stop\n  x | \n  x | Stop\n", "t.rules");
        Assert.That(r.Diagnostics.Select(d => d.ToString()), Is.EqualTo(new[]
        {
            "t.rules:4:3: error: empty value in a cell (use - for any value)",
            "t.rules:5:6: error: this row has 3 cells but the header has 2 columns",
            "t.rules:6:6: error: expected an aspect name in the aspect column",
        }));
        Assert.That(r.Book!.Patterns[0].Body, Has.Count.EqualTo(1));
    }

    [Test]
    public void DuplicateSlotInHeader_IsError()
    {
        var r = RuleBookParser.Parse("book \"T\"\npattern p(b, b)\n  when b is occupied -> Stop\n", "t.rules");
        Assert.That(r.Diagnostics.Select(d => d.ToString()),
            Is.EqualTo(new[] { "t.rules:2:14: error: slot 'b' appears twice" }));

        r = RuleBookParser.Parse("book \"T\"\ntable q(b: block, b)\n  b        | aspect\n  occupied | Stop\n", "t.rules");
        Assert.That(r.Diagnostics.Select(d => d.ToString()),
            Is.EqualTo(new[] { "t.rules:2:19: error: slot 'b' appears twice" }));
    }
}
