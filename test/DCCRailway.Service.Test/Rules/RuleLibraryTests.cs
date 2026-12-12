using DCCRailway.Service.Rules;

namespace DCCRailway.Service.Test.Rules;

[TestFixture]
public class RuleLibraryTests
{
    private static string FixtureText(string name) =>
        File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "Rules", "Books", name));

    private const string Base =
        "book \"Base\"\n" +                                       // 1
        "stop \"Stop\"\n" +                                       // 2
        "aspects\n" +                                             // 3
        "  Clear    = top green, bottom red\n" +                  // 4
        "  Approach = top yellow, bottom red\n" +                 // 5
        "  Stop     = top red, bottom red\n" +                    // 6
        "pattern block-signal(next, nextSignal)\n" +              // 7
        "  when next is occupied   -> Stop\n" +                   // 8
        "  when nextSignal is Stop -> Approach\n" +               // 9
        "  otherwise               -> Clear\n";                   // 10

    private static RuleLibraryLoad Load(params (string File, string Text)[] books) => RuleLibrary.FromTexts(books);

    private static IEnumerable<Diagnostic> Errors(RuleLibraryLoad load) =>
        load.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error);

    private static RuleLibrary LoadClean(params (string File, string Text)[] books)
    {
        var load = Load(books);
        Assert.That(load.Diagnostics, Is.Empty, string.Join("\n", load.Diagnostics));
        return load.Library;
    }

    private static ResolvedBook Book(RuleLibrary library, string name)
    {
        Assert.That(library.TryGetBook(name, out var book), Is.True, $"book '{name}' not loaded");
        return book;
    }

    [Test]
    public void Fixtures_LoadCleanly()
    {
        var library = LoadClean(("placeholder-ucor.rules", FixtureText("placeholder-ucor.rules")),
            ("my-layout.rules", FixtureText("my-layout.rules")),
            ("table-forms.rules", FixtureText("table-forms.rules")));

        Assert.That(library.Books.Select(b => b.Name), Is.EquivalentTo(new[] { "UCOR 1970s", "My layout", "Table forms" }));
    }

    [Test]
    public void Extends_InheritsAndReplaces()
    {
        var library = LoadClean(("placeholder-ucor.rules", FixtureText("placeholder-ucor.rules")),
            ("my-layout.rules", FixtureText("my-layout.rules")));

        var mine = Book(library, "my layout");
        Assert.That(mine.Name, Is.EqualTo("My layout"));
        Assert.That(mine.StopAspect, Is.EqualTo("Stop"));
        Assert.That(mine.Aspects.Keys, Is.EquivalentTo(new[] { "Clear", "Approach", "Medium to Clear", "Medium to Approach", "Restricting", "Stop" }));

        // The replaced aspect comes from the child, the others from the parent.
        var approach = mine.Aspects["Approach"];
        Assert.That(approach.Span.File, Is.EqualTo("my-layout.rules"));
        Assert.That(approach.Heads[0].Lamps[0], Is.EqualTo(new LampSetting("yellow", LampMode.Flash)));
        Assert.That(mine.Aspects["Clear"].Span.File, Is.EqualTo("placeholder-ucor.rules"));

        // The replaced pattern comes from the child; the other is inherited.
        Assert.That(mine.Patterns.Keys, Is.EquivalentTo(new[] { "block-signal", "turnout-signal" }));
        Assert.That(mine.Patterns["block-signal"].Book, Is.EqualTo("My layout"));
        Assert.That(mine.Patterns["block-signal"].Span, Is.EqualTo(new SourceSpan("my-layout.rules", 10, 1)));
        Assert.That(mine.Patterns["turnout-signal"].Book, Is.EqualTo("UCOR 1970s"));

        // The parent is unchanged.
        var ucor = Book(library, "UCOR 1970s");
        Assert.That(ucor.Aspects["Approach"].Span.File, Is.EqualTo("placeholder-ucor.rules"));
        Assert.That(ucor.Patterns["block-signal"].Book, Is.EqualTo("UCOR 1970s"));
    }

    [Test]
    public void Extends_ChildOverridesStop()
    {
        var library = LoadClean(("base.rules", Base),
            ("child.rules", "book \"Child\"\nextends \"Base\"\nstop \"approach\"\n"));

        Assert.That(Book(library, "Child").StopAspect, Is.EqualTo("Approach"));
    }

    [Test]
    public void Extends_Chain_Resolves()
    {
        var library = LoadClean(("c.rules", "book \"C\"\nextends \"B\"\naspects\n  Extra = top white\n"),
            ("base.rules", Base),
            ("b.rules", "book \"B\"\nextends \"Base\"\n"));

        var c = Book(library, "C");
        Assert.That(c.StopAspect, Is.EqualTo("Stop"));
        Assert.That(c.Aspects, Has.Count.EqualTo(4));
        Assert.That(c.Patterns.Keys, Is.EquivalentTo(new[] { "block-signal" }));
    }

    [Test]
    public void Extends_ReplacementWithDifferentSlots_IsError()
    {
        var load = Load(("base.rules", Base),
            ("child.rules", "book \"Child\"\nextends \"Base\"\npattern block-signal(ahead, nextSignal)\n  when ahead is occupied -> Stop\n"));

        Assert.That(Errors(load).Select(d => d.ToString()), Is.EquivalentTo(new[]
        {
            "child.rules:3:1: error: pattern 'block-signal' replaces the one in book 'Base' but its slots differ (ahead, nextSignal instead of next, nextSignal); keep the same slot names so bindings still work"
        }));
    }

    [Test]
    public void Extends_Loop_IsError()
    {
        var load = Load(("a.rules", "book \"A\"\nextends \"B\"\n"),
            ("b.rules", "book \"B\"\nextends \"A\"\n"),
            ("c.rules", "book \"C\"\nextends \"A\"\n"));

        Assert.That(Errors(load).Select(d => d.ToString()), Is.EquivalentTo(new[]
        {
            "a.rules:1:1: error: book 'A' extends itself: A -> B -> A",
            "b.rules:1:1: error: book 'B' extends itself: B -> A -> B",
            "c.rules:1:1: error: book 'C' extends 'A', which has errors"
        }));
        Assert.That(load.Library.Books, Is.Empty);
    }

    [Test]
    public void MissingParent_IsError()
    {
        var load = Load(("child.rules", "book \"Child\"\nextends \"Nowhere\"\n"));

        Assert.That(Errors(load).Select(d => d.ToString()),
            Is.EqualTo(new[] { "child.rules:1:1: error: book 'Child' extends 'Nowhere', which isn't loaded" }));
        Assert.That(load.Library.TryGetBook("Child", out _), Is.False);
    }

    [Test]
    public void DuplicateBookName_IsError()
    {
        var load = Load(("one.rules", Base), ("two.rules", Base.Replace("\"Base\"", "\"BASE\"")));

        Assert.That(Errors(load).Select(d => d.ToString()),
            Is.EqualTo(new[] { "two.rules:1:1: error: book 'BASE' is already loaded from one.rules" }));
        Assert.That(load.Library.Books, Has.Count.EqualTo(1));
    }

    [Test]
    public void MissingStop_WithNoParent_IsError()
    {
        var load = Load(("t.rules", "book \"T\"\naspects\n  Stop = top red\n"));

        Assert.That(Errors(load).Select(d => d.ToString()),
            Is.EqualTo(new[] { "t.rules:1:1: error: book 'T' has no 'stop' line, so it has no safe aspect (add stop \"<aspect>\")" }));
    }

    [Test]
    public void StopNotAnAspect_IsError()
    {
        var load = Load(("t.rules", "book \"T\"\nstop \"Halt\"\naspects\n  Stop = top red\n"));

        Assert.That(Errors(load).Select(d => d.ToString()),
            Is.EqualTo(new[] { "t.rules:1:1: error: stop aspect 'Halt' is not an aspect of book 'T'" }));
    }

    [Test]
    public void DuplicateAspectOrPatternInOneBook_IsError()
    {
        var load = Load(("t.rules", Base + "pattern block-signal(next, nextSignal)\n  otherwise -> Stop\naspects\n  CLEAR = top green\n"));

        Assert.That(Errors(load).Select(d => d.ToString()), Is.EquivalentTo(new[]
        {
            "t.rules:11:1: error: pattern 'block-signal' is defined twice in book 'Base' (first at line 7)",
            "t.rules:14:3: error: aspect 'CLEAR' is defined twice in book 'Base' (first at line 4)"
        }));
    }

    [Test]
    public void SlotKinds_Inferred()
    {
        var library = LoadClean(("placeholder-ucor.rules", FixtureText("placeholder-ucor.rules")));

        var slots = Book(library, "UCOR 1970s").Patterns["turnout-signal"].Slots;
        Assert.That(slots, Is.EqualTo(new Dictionary<string, SlotKind>
        {
            ["next"] = SlotKind.Block, ["turnout"] = SlotKind.Turnout, ["diverging"] = SlotKind.Block,
            ["nextSignal"] = SlotKind.Signal, ["divSignal"] = SlotKind.Signal
        }));
        Assert.That(slots.Keys, Is.EqualTo(new[] { "next", "turnout", "diverging", "nextSignal", "divSignal" }), "header order");
    }

    [Test]
    public void SlotKinds_KindWordsAreCaseInsensitive_AndUnknownOrNegationKeepTheKind()
    {
        var library = LoadClean(("t.rules", Base + "pattern p(a, b, c)\n  when a is unknown or a is OCCUPIED -> Stop\n  when b is not Thrown -> Stop\n  when not c is approach -> Stop\n"));

        Assert.That(Book(library, "Base").Patterns["p"].Slots, Is.EqualTo(new Dictionary<string, SlotKind>
            { ["a"] = SlotKind.Block, ["b"] = SlotKind.Turnout, ["c"] = SlotKind.Signal }));
    }

    [Test]
    public void SignalSlot_MayNameAnAspectCalledClear()
    {
        // "Clear" is also a block word; in a slot that names other aspects it reads as the aspect.
        var library = LoadClean(("t.rules", Base + "pattern p(s)\n  when s is Clear or Approach -> Clear\n"));

        Assert.That(Book(library, "Base").Patterns["p"].Slots["s"], Is.EqualTo(SlotKind.Signal));
    }

    [Test]
    public void SlotUsedAsTwoKinds_IsError()
    {
        var load = Load(("t.rules", Base + "pattern p(a)\n  when a is occupied -> Stop\n  when a is normal -> Stop\n  when a is Stop -> Stop\n"));

        Assert.That(Errors(load).Select(d => d.ToString()), Is.EquivalentTo(new[]
        {
            "t.rules:13:8: error: slot 'a' is used as a turnout here but as a block at line 12",
            "t.rules:14:8: error: slot 'a' is used as a signal here but as a block at line 12"
        }));
    }

    [Test]
    public void UnknownOnlySlot_IsError()
    {
        var load = Load(("t.rules", Base + "pattern p(a)\n  when a is unknown -> Stop\n"));

        Assert.That(Errors(load).Select(d => d.ToString()), Is.EqualTo(new[]
        {
            "t.rules:12:8: error: slot 'a' is ambiguous: declare it, e.g. a: block or a: signal"
        }));
    }

    [Test]
    public void UndeclaredAmbiguousSlot_IsError()
    {
        // Base has an aspect called Clear, so `is clear` alone can't tell a block from a signal.
        var load = Load(("t.rules", Base + "pattern p(a, b)\n  when a is clear or a is unknown -> Clear\n  when b is clear or b is occupied -> Stop\n"));

        Assert.That(Errors(load).Select(d => d.ToString()), Is.EqualTo(new[]
        {
            "t.rules:12:8: error: slot 'a' is ambiguous: declare it, e.g. a: block or a: signal"
        }));
        Assert.That(Book(load.Library, "Base").Patterns["p"].Slots, Is.EqualTo(new Dictionary<string, SlotKind> { ["b"] = SlotKind.Block }));
    }

    [Test]
    public void UndeclaredClear_IsABlock_WhenTheBookHasNoClearAspect()
    {
        var library = LoadClean(("t.rules", "book \"T\"\nstop \"Stop\"\naspects\n  Stop = top red\npattern p(a)\n  when a is clear -> Stop\n"));

        Assert.That(Book(library, "T").Patterns["p"].Slots["a"], Is.EqualTo(SlotKind.Block));
    }

    [Test]
    public void DeclaredKind_ResolvesClearAmbiguity()
    {
        var library = LoadClean(("t.rules", Base + "pattern p(a: block, s: SIGNAL)\n  when a is clear and s is clear -> Clear\n"));

        Assert.That(Book(library, "Base").Patterns["p"].Slots, Is.EqualTo(new Dictionary<string, SlotKind>
            { ["a"] = SlotKind.Block, ["s"] = SlotKind.Signal }));
    }

    [Test]
    public void DeclaredKindDisagreesWithUse_IsError()
    {
        var load = Load(("t.rules", Base + "table p(next: block, s: signal, t: turnout)\n  next   | s        | t     | aspect\n  thrown | occupied | Stop  | Stop\n  clear  | Approach | normal | Clear\n"));

        Assert.That(Errors(load).Select(d => d.ToString()), Is.EquivalentTo(new[]
        {
            "t.rules:13:3: error: slot 'next' is declared a block but is used as a turnout here",
            "t.rules:13:12: error: slot 's' is declared a signal but is used as a block here",
            "t.rules:13:23: error: slot 't' is declared a turnout but is used as a signal here"
        }));
    }

    // An unknown signal reads as its stop aspect, so testing a signal slot for unknown would never mean what it says.
    [TestCase("pattern p(s)\n  when s is unknown or Stop -> Stop\n", 12, 8)]                        // inferred, text
    [TestCase("pattern p(s: signal)\n  when s is unknown -> Stop\n", 12, 8)]                          // declared, text
    [TestCase("pattern p(s: signal)\n  when s is not unknown -> Clear\n", 12, 8)]                     // declared, negated
    [TestCase("pattern p(s)\n  when not s is Approach/x or s is Clear or unknown -> Stop\n", 12, 31)] // inferred, value list
    [TestCase("table p(s)\n  s | aspect\n  !unknown | Clear\n  Stop | Stop\n", 13, 3)]               // inferred, table !unknown
    [TestCase("table p(s: signal)\n  s | aspect\n  Stop/unknown | Stop\n", 13, 3)]                   // declared, table a/unknown
    public void UnknownOnSignalSlot_IsError(string pattern, int line, int col)
    {
        var load = Load(("t.rules", Base + pattern));

        Assert.That(Errors(load).Select(d => d.ToString()), Is.EqualTo(new[]
        {
            $"t.rules:{line}:{col}: error: slot 's': an unknown signal reads as its stop aspect; test `is Stop` instead"
        }));
    }

    [Test]
    public void DeclaredUnusedSlot_IsInSlots()
    {
        var load = Load(("t.rules", Base + "pattern p(a, spare: turnout)\n  when a is occupied -> Stop\n"));

        Assert.That(load.Diagnostics, Is.Empty, string.Join("\n", load.Diagnostics));
        Assert.That(Book(load.Library, "Base").Patterns["p"].Slots, Is.EqualTo(new Dictionary<string, SlotKind>
            { ["a"] = SlotKind.Block, ["spare"] = SlotKind.Turnout }));
    }

    [Test]
    public void UnusedSlot_IsWarning_AndHasNoKind()
    {
        var load = Load(("t.rules", Base + "pattern p(a, spare)\n  when a is occupied -> Stop\n"));

        Assert.That(load.Diagnostics.Select(d => d.ToString()), Is.EqualTo(new[]
        {
            "t.rules:11:1: warning: slot 'spare' of pattern 'p' is never used"
        }));
        Assert.That(Book(load.Library, "Base").Patterns["p"].Slots.Keys, Is.EqualTo(new[] { "a" }));
    }

    [Test]
    public void ConditionNamingSlotNotInHeader_IsError()
    {
        var load = Load(("t.rules", Base + "pattern p(a)\n  when a is occupied -> Stop\n  when A is clear -> Clear\n"));

        Assert.That(Errors(load).Select(d => d.ToString()), Is.EqualTo(new[]
        {
            "t.rules:13:8: error: 'A' is not a slot of pattern 'p' (slots: a)"
        }));
    }

    [Test]
    public void UnknownOutputAspect_IsError()
    {
        var load = Load(("t.rules", Base + "pattern p(a)\n  when a is occupied\n    when a is unknown -> Restricting\n  otherwise -> Go\n"));

        Assert.That(Errors(load).Select(d => d.ToString()), Is.EquivalentTo(new[]
        {
            "t.rules:13:5: error: aspect 'Restricting' is not in book 'Base'",
            "t.rules:14:3: error: aspect 'Go' is not in book 'Base'"
        }));
    }

    [Test]
    public void ToSignalSystem_MapsLamps()
    {
        var library = LoadClean(("placeholder-ucor.rules", FixtureText("placeholder-ucor.rules")),
            ("t.rules", "book \"T\"\nstop \"Stop\"\naspects\n  Stop = top red\n  Odd = top red + flashing yellow, bottom green\n"));

        var system = Book(library, "UCOR 1970s").ToSignalSystem();
        Assert.That(system.Id, Is.EqualTo("UCOR 1970s"));
        Assert.That(system.Aspects.Keys, Has.Member("Medium to Approach"));
        var restricting = system.Aspects["Restricting"];
        Assert.That(restricting.Keys, Is.EquivalentTo(new[] { "top", "bottom" }));
        Assert.That(restricting["top"], Is.EqualTo(new Dictionary<string, string> { ["red"] = "on" }));
        Assert.That(restricting["bottom"], Is.EqualTo(new Dictionary<string, string> { ["red"] = "flash" }));

        var odd = Book(library, "T").ToSignalSystem().Aspects["Odd"];
        Assert.That(odd["top"], Is.EqualTo(new Dictionary<string, string> { ["red"] = "on", ["yellow"] = "flash" }));
        Assert.That(odd["bottom"], Is.EqualTo(new Dictionary<string, string> { ["green"] = "on" }));
    }

    [Test]
    public void AspectNames_CaseAndSpaceInsensitive()
    {
        var library = LoadClean(("placeholder-ucor.rules", FixtureText("placeholder-ucor.rules")),
            ("t.rules", "book \"T\"\nstop \"  sTOP \"\naspects\n  Stop = top red\n  Go = top green\npattern p(s)\n  when s is medium   TO clear -> go\n"));

        var ucor = Book(library, "ucor 1970S");
        Assert.That(ucor.CanonicalAspect("medium   to  CLEAR"), Is.EqualTo("Medium to Clear"));
        Assert.That(ucor.CanonicalAspect(" Stop "), Is.EqualTo("Stop"));
        Assert.That(ucor.CanonicalAspect("Medium"), Is.Null);
        Assert.That(ucor.Aspects.ContainsKey("MEDIUM TO APPROACH"), Is.True);
        Assert.That(Book(library, "T").StopAspect, Is.EqualTo("Stop"));
    }

    [Test]
    public void Empty_HasNoBooks()
    {
        Assert.That(RuleLibrary.Empty.Books, Is.Empty);
        Assert.That(RuleLibrary.Empty.TryGetBook("x", out _), Is.False);
    }

    [Test]
    public void ParseDiagnostics_ArePassedThrough_AndTheBookStillLoads()
    {
        var load = Load(("t.rules", Base + "pattern q(a)\n  when a is -> Stop\n"));

        Assert.That(Errors(load).Select(d => d.At), Is.EqualTo(new[] { new SourceSpan("t.rules", 12, 13) }));
        Assert.That(load.Library.TryGetBook("Base", out _), Is.True);
    }

    [Test]
    public void Load_ReadsFilesRelativeToBaseDirectory_AndReportsMissingOnes()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rule-library-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "base.rules"), Base);
            var load = RuleLibrary.Load(["base.rules", "missing.rules"], dir);

            Assert.That(load.Library.TryGetBook("Base", out var book), Is.True);
            Assert.That(book.Patterns["block-signal"].Span.File, Is.EqualTo("base.rules"));
            Assert.That(load.Diagnostics, Has.Count.EqualTo(1));
            Assert.That(load.Diagnostics[0].ToString(), Does.StartWith("missing.rules:1:1: error: can't read rule book: "));
        }
        finally
        {
            File.Delete(Path.Combine(dir, "base.rules"));
            Directory.Delete(dir);
        }
    }

    [Test]
    public void DuplicateSlots_AreReported_AndDoNotThrow()
    {
        const string text =
            "book \"Dup\"\n" +                                     // 1
            "stop \"Stop\"\n" +                                    // 2
            "aspects\n" +                                          // 3
            "  Clear = top green\n" +                              // 4
            "  Stop  = top red\n" +                                // 5
            "pattern p(b, b)\n" +                                  // 6
            "  when b is occupied -> Stop\n" +                     // 7
            "  otherwise          -> Clear\n" +                    // 8
            "table q(b: block, b)\n" +                             // 9
            "  b        | aspect\n" +                              // 10
            "  occupied | Stop\n" +                                // 11
            "  -        | Clear\n";                                // 12

        RuleLibraryLoad load = null!;
        Assert.DoesNotThrow(() => load = Load(("dup.rules", text)));
        Assert.That(Errors(load).Select(d => d.ToString()), Is.SupersetOf(new[]
        {
            "dup.rules:6:14: error: slot 'b' appears twice",
            "dup.rules:9:19: error: slot 'b' appears twice"
        }), string.Join("\n", load.Diagnostics));
    }
}
