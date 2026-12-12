using DCCRailway.Service.Rules;

namespace DCCRailway.Service.Test.Rules;

[TestFixture]
public class RuleEvaluatorTests
{
    // A small test book (not UCOR), so these tests don't change when the UCOR book is corrected.
    private const string TestBook =
        "book \"Test\"\n" +                                                          // 1
        "stop \"Stop\"\n" +                                                          // 2
        "aspects\n" +                                                                // 3
        "  Clear              = top green,  bottom red\n" +                          // 4
        "  Approach           = top yellow, bottom red\n" +                          // 5
        "  Medium to Clear    = top red,    bottom green\n" +                        // 6
        "  Medium to Approach = top red,    bottom yellow\n" +                       // 7
        "  Stop               = top red,    bottom red\n" +                          // 8
        "\n" +                                                                       // 9
        "pattern turnout-signal(next, turnout, diverging, nextSignal, divSignal)\n" + // 10
        "  when turnout is unknown          -> Stop\n" +                             // 11
        "  when turnout is normal\n" +                                               // 12
        "    when next is occupied          -> Stop\n" +                             // 13
        "    when nextSignal is Stop        -> Approach\n" +                         // 14
        "    otherwise                      -> Clear\n" +                            // 15
        "  when turnout is thrown\n" +                                               // 16
        "    when diverging is occupied     -> Stop\n" +                             // 17
        "    when divSignal is Stop         -> Medium to Approach\n" +               // 18
        "    otherwise                      -> Medium to Clear\n" +                  // 19
        "\n" +                                                                       // 20
        "pattern no-otherwise(next: block)\n" +                                             // 21
        "  when next is clear -> Clear\n" +                                          // 22
        "\n" +                                                                       // 23
        "pattern fall-through(next: Block, turnout)\n" +                                    // 24
        "  when turnout is normal\n" +                                               // 25
        "    when next is clear -> Clear\n" +                                        // 26
        "  when next is clear -> medium  to CLEAR\n" +                               // 27
        "\n" +                                                                       // 28
        "pattern logic(b: block)\n" +                                                    // 29
        "  when b is not clear -> Stop\n" +                                          // 30
        "  otherwise -> Clear\n" +                                                   // 31
        "pattern not-occupied(b)\n" +                                                // 32
        "  when b is not occupied -> Clear\n" +                                      // 33
        "pattern not-clear(b: block)\n" +                                                   // 34
        "  when not b is clear -> Stop\n" +                                          // 35
        "  otherwise -> Clear\n" +                                                   // 36
        "pattern not-not-occupied(b)\n" +                                            // 37
        "  when not b is occupied -> Clear\n" +                                      // 38
        "pattern signal(s)\n" +                                                      // 39
        "  when s is stop or Medium   to Approach -> Approach\n" +                   // 40
        "  otherwise -> Clear\n" +                                                   // 41
        "pattern signal-not(s)\n" +                                                  // 42
        "  when s is not Stop -> Clear\n" +                                          // 43
        "table none-of(t, s)\n" +                                                    // 44
        "  t             | s                 | aspect\n" +                           // 45
        "  !normal/thrown | -                | Stop\n" +                             // 46
        "  -             | !Stop/Approach    | Clear\n" +                            // 47
        "  -             | -                 | Approach\n" +                         // 48
        "pattern turnout-unknown(t)\n" +                                             // 49
        "  when t is normal or thrown -> Clear\n" +                                  // 50
        "pattern clear-signal(s: signal)\n" +                                        // 51
        "  when s is clear -> Approach\n";                                           // 52

    private ResolvedBook _book = null!;

    [OneTimeSetUp]
    public void LoadBook()
    {
        var load = RuleLibrary.FromTexts([("test.rules", TestBook)]);
        Assert.That(load.Diagnostics, Is.Empty, string.Join("\n", load.Diagnostics));
        Assert.That(load.Library.TryGetBook("Test", out _book), Is.True);
    }

    private static SlotValue Block(string? v) => new(SlotKind.Block, v);
    private static SlotValue Turnout(string? v) => new(SlotKind.Turnout, v);
    private static SlotValue Signal(string? v) => new(SlotKind.Signal, v);

    private RuleOutcome Eval(string pattern, Dictionary<string, SlotValue> values, Func<string, string>? unknownSignalAs = null) =>
        RuleEvaluator.Evaluate(_book.Patterns[pattern], _book, s => values[s], unknownSignalAs);

    private RuleOutcome TurnoutSignal(string? turnout, string? next = "clear", string? diverging = "clear",
        string? nextSignal = "Clear", string? divSignal = "Clear") =>
        Eval("turnout-signal", new Dictionary<string, SlotValue>
        {
            ["turnout"] = Turnout(turnout), ["next"] = Block(next), ["diverging"] = Block(diverging),
            ["nextSignal"] = Signal(nextSignal), ["divSignal"] = Signal(divSignal)
        });

    private static SourceSpan Line(int line, int col) => new("test.rules", line, col);

    // ---------------------------------------------------------------- the spec's turnout-signal table

    [Test]
    public void BOccupied_IsStop() =>
        Assert.That(TurnoutSignal("normal", next: "occupied"), Is.EqualTo(new RuleOutcome("Stop", Line(13, 5))));

    [Test]
    public void NextSignalStop_IsApproach() =>
        Assert.That(TurnoutSignal("normal", nextSignal: "Stop"), Is.EqualTo(new RuleOutcome("Approach", Line(14, 5))));

    [Test]
    public void AllClear_IsClear() =>
        Assert.That(TurnoutSignal("normal"), Is.EqualTo(new RuleOutcome("Clear", Line(15, 5))));

    [Test]
    public void Thrown_CClear_DivSignalStop_IsMediumToApproach() =>
        Assert.That(TurnoutSignal("thrown", next: "occupied", divSignal: "Stop"), Is.EqualTo(new RuleOutcome("Medium to Approach", Line(18, 5))));

    [Test]
    public void Thrown_CClear_IsMediumToClear() =>
        Assert.That(TurnoutSignal("thrown", next: "occupied", nextSignal: "Stop"), Is.EqualTo(new RuleOutcome("Medium to Clear", Line(19, 5))));

    [Test]
    public void Thrown_COccupied_IsStop() =>
        Assert.That(TurnoutSignal("thrown", diverging: "occupied"), Is.EqualTo(new RuleOutcome("Stop", Line(17, 5))));

    [Test]
    public void TurnoutUnknown_IsStop() =>
        Assert.That(TurnoutSignal(null), Is.EqualTo(new RuleOutcome("Stop", Line(11, 3))));

    [Test]
    public void NextUnknown_IsStop_BecauseOccupiedMatchesUnknown() =>
        Assert.That(TurnoutSignal("normal", next: null), Is.EqualTo(new RuleOutcome("Stop", Line(13, 5))));

    [Test]
    public void DivergingUnknown_IsStop() =>
        Assert.That(TurnoutSignal("thrown", diverging: null), Is.EqualTo(new RuleOutcome("Stop", Line(17, 5))));

    [Test]
    public void NoRuleMatches_IsStop_WithNoRule() =>
        Assert.That(Eval("no-otherwise", new() { ["next"] = Block("occupied") }), Is.EqualTo(new RuleOutcome("Stop", null)));

    [Test]
    public void NoRuleMatches_UnknownBlock_IsStop() =>
        Assert.That(Eval("no-otherwise", new() { ["next"] = Block(null) }), Is.EqualTo(new RuleOutcome("Stop", null)));

    [Test]
    public void Group_WithNoMatchingChild_FallsThrough_AndAspectIsAsWrittenInTheBook()
    {
        var outcome = Eval("fall-through", new() { ["turnout"] = Turnout("normal"), ["next"] = Block("clear") });
        Assert.That(outcome, Is.EqualTo(new RuleOutcome("Clear", Line(26, 5))));

        outcome = Eval("fall-through", new() { ["turnout"] = Turnout("normal"), ["next"] = Block("occupied") });
        Assert.That(outcome, Is.EqualTo(new RuleOutcome("Stop", null)));

        // turnout thrown: the group doesn't apply; the next rule does, reported as written in the aspects section.
        outcome = Eval("fall-through", new() { ["turnout"] = Turnout("thrown"), ["next"] = Block("clear") });
        Assert.That(outcome, Is.EqualTo(new RuleOutcome("Medium to Clear", Line(27, 3))));
    }

    [Test]
    public void TurnoutUnknown_MatchesNeitherNormalNorThrown()
    {
        Assert.That(Eval("turnout-unknown", new() { ["t"] = Turnout(null) }).Rule, Is.Null);
        Assert.That(Eval("turnout-unknown", new() { ["t"] = Turnout("thrown") }).Rule, Is.EqualTo(Line(50, 3)));
    }

    // ---------------------------------------------------------------- negation after the unknown rules

    // `is not clear` on an unknown block matches: unknown is not "clear".
    [TestCase("clear", "Clear")]
    [TestCase("occupied", "Stop")]
    [TestCase(null, "Stop")]
    public void IsNotClear(string? b, string aspect) =>
        Assert.That(Eval("logic", new() { ["b"] = Block(b) }).Aspect, Is.EqualTo(aspect));

    // `is occupied` matches unknown, so `is not occupied` must not.
    [TestCase("clear", true)]
    [TestCase("occupied", false)]
    [TestCase(null, false)]
    public void IsNotOccupied_DoesNotMatchUnknown(string? b, bool matches) =>
        Assert.That(Eval("not-occupied", new() { ["b"] = Block(b) }).Rule != null, Is.EqualTo(matches));

    [TestCase("clear", "Clear")]
    [TestCase("occupied", "Stop")]
    [TestCase(null, "Stop")]
    public void NotIsClear(string? b, string aspect) =>
        Assert.That(Eval("not-clear", new() { ["b"] = Block(b) }).Aspect, Is.EqualTo(aspect));

    [TestCase("clear", true)]
    [TestCase("occupied", false)]
    [TestCase(null, false)]
    public void NotIsOccupied_DoesNotMatchUnknown(string? b, bool matches) =>
        Assert.That(Eval("not-not-occupied", new() { ["b"] = Block(b) }).Rule != null, Is.EqualTo(matches));

    // `!a/b` matches none of the values; an unknown turnout is neither normal nor thrown.
    [TestCase("normal", "Stop", "Approach")]
    [TestCase("normal", "Clear", "Clear")]
    [TestCase("thrown", "Approach", "Approach")]
    [TestCase(null, "Clear", "Stop")]
    [TestCase("normal", "Medium to Clear", "Clear")]
    public void NoneOf(string? t, string s, string aspect) =>
        Assert.That(Eval("none-of", new() { ["t"] = Turnout(t), ["s"] = Signal(s) }).Aspect, Is.EqualTo(aspect));

    // ---------------------------------------------------------------- signal slots

    [TestCase("Stop", "Approach")]
    [TestCase("Medium to Approach", "Approach")]
    [TestCase("MEDIUM  TO  APPROACH", "Approach")]
    [TestCase("Clear", "Clear")]
    public void SignalAspects_MatchCaseAndSpaceInsensitively(string s, string aspect) =>
        Assert.That(Eval("signal", new() { ["s"] = Signal(s) }).Aspect, Is.EqualTo(aspect));

    [Test]
    public void UnknownSignal_ReadsAsThisBooksStop_WhenNoMapperIsGiven()
    {
        Assert.That(Eval("signal", new() { ["s"] = Signal(null) }), Is.EqualTo(new RuleOutcome("Approach", Line(40, 3))));
        Assert.That(Eval("signal-not", new() { ["s"] = Signal(null) }), Is.EqualTo(new RuleOutcome("Stop", null)));
    }

    [Test]
    public void UnknownSignal_ReadsAsTheBoundSignalsStop_WhenAMapperIsGiven()
    {
        var asked = new List<string>();
        var outcome = Eval("signal", new() { ["s"] = Signal(null) }, slot =>
        {
            asked.Add(slot);
            return "Danger";          // the bound signal's own book calls its stop aspect "Danger"
        });

        Assert.That(asked, Is.EqualTo(new[] { "s" }));
        Assert.That(outcome, Is.EqualTo(new RuleOutcome("Clear", Line(41, 3))));
    }

    // The book has an aspect called Clear, so `s is clear` is ambiguous unless the slot is declared; declared a
    // signal, it is the aspect Clear and is read from the bound signal.
    [TestCase("Clear", true)]
    [TestCase("CLEAR", true)]
    [TestCase("Stop", false)]
    public void DeclaredKind_ResolvesClearAmbiguity(string aspect, bool matches)
    {
        Assert.That(_book.Patterns["clear-signal"].Slots["s"], Is.EqualTo(SlotKind.Signal));
        var outcome = Eval("clear-signal", new() { ["s"] = Signal(aspect) });
        Assert.That(outcome, Is.EqualTo(matches ? new RuleOutcome("Approach", Line(52, 3)) : new RuleOutcome("Stop", null)));
    }

    [Test]
    public void DeclaredBlock_ClearMeansBlockClear()
    {
        Assert.That(_book.Patterns["no-otherwise"].Slots["next"], Is.EqualTo(SlotKind.Block));
        Assert.That(Eval("no-otherwise", new() { ["next"] = Block("clear") }).Aspect, Is.EqualTo("Clear"));
    }

    [Test]
    public void OutputAspectNotInTheBook_FailsSafeToStop()
    {
        // Only a library loaded with errors can hold such a rule; the evaluator still never shows a name the book lacks.
        var load = RuleLibrary.FromTexts([("bad.rules", "book \"Bad\"\nstop \"Stop\"\naspects\n  Stop = top red\npattern p(b)\n  when b is occupied -> Go\n")]);
        Assert.That(load.Diagnostics.Select(d => d.ToString()), Is.EqualTo(new[] { "bad.rules:6:3: error: aspect 'Go' is not in book 'Bad'" }));
        Assert.That(load.Library.TryGetBook("Bad", out var bad), Is.True);

        var outcome = RuleEvaluator.Evaluate(bad.Patterns["p"], bad, _ => new SlotValue(SlotKind.Block, "occupied"));

        Assert.That(outcome, Is.EqualTo(new RuleOutcome("Stop", new SourceSpan("bad.rules", 6, 3))));
    }

    [Test]
    public void KnownSignal_DoesNotAskTheMapper()
    {
        var outcome = Eval("signal", new() { ["s"] = Signal("Stop") }, _ => throw new AssertionException("mapper called"));
        Assert.That(outcome.Aspect, Is.EqualTo("Approach"));
    }

    // ---------------------------------------------------------------- values outside the vocabulary

    [TestCase("true")]
    [TestCase("")]
    [TestCase("thrown")]
    public void BlockValueNotClearOrOccupied_IsUnknown(string value) =>
        Assert.That(Eval("not-occupied", new() { ["b"] = Block(value) }), Is.EqualTo(new RuleOutcome("Stop", null)));

    [Test]
    public void BlockValueInVocabulary_IsKnown() =>
        Assert.That(Eval("not-occupied", new() { ["b"] = Block(" CLEAR ") }), Is.EqualTo(new RuleOutcome("Clear", Line(33, 3))));

    [TestCase("true")]
    [TestCase("")]
    [TestCase("occupied")]
    public void TurnoutValueNotNormalOrThrown_IsUnknown(string value) =>
        Assert.That(TurnoutSignal(value), Is.EqualTo(new RuleOutcome("Stop", Line(11, 3))));
}
