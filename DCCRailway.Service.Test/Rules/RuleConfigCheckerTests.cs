using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using DCCRailway.Service.Rules;
using Serilog.Core;

namespace DCCRailway.Service.Test.Rules;

[TestFixture]
public class RuleConfigCheckerTests
{
    // Line numbers matter: several tests name them.
    private const string TestBook =
        "book \"Test\"\n" +                                                          // 1
        "stop \"Stop\"\n" +                                                          // 2
        "aspects\n" +                                                                // 3
        "  Clear              = top green,  bottom red\n" +                          // 4
        "  Approach           = top yellow, bottom red\n" +                          // 5
        "  Medium to Clear    = top red,    bottom green\n" +                        // 6
        "  Medium to Approach = top red,    bottom yellow\n" +                       // 7
        "  Stop               = top red,    bottom red\n" +                          // 8
        "  Odd                = top red + yellow\n" +                                // 9
        "\n" +                                                                       // 10
        "pattern block-signal(next, nextSignal)\n" +                                 // 11
        "  when next is occupied     -> Stop\n" +                                    // 12
        "  when nextSignal is Stop   -> Approach\n" +                                // 13
        "  otherwise                 -> Clear\n" +                                   // 14
        "\n" +                                                                       // 15
        "pattern turnout-signal(next, turnout, diverging, nextSignal, divSignal)\n" + // 16
        "  when turnout is unknown          -> Stop\n" +                             // 17
        "  when turnout is normal\n" +                                               // 18
        "    when next is occupied          -> Stop\n" +                             // 19
        "    when nextSignal is Stop        -> Approach\n" +                         // 20
        "    otherwise                      -> Clear\n" +                            // 21
        "  when turnout is thrown\n" +                                               // 22
        "    when diverging is occupied     -> Stop\n" +                             // 23
        "    when divSignal is Stop         -> Medium to Approach\n" +               // 24
        "    otherwise                      -> Medium to Clear\n" +                  // 25
        "\n" +                                                                       // 26
        "pattern end-signal(next)\n" +                                               // 27
        "  when next is occupied -> Stop\n" +                                        // 28
        "  otherwise             -> Clear\n" +                                       // 29
        "\n" +                                                                       // 30
        "pattern shadowed(b: block)\n" +                                             // 31
        "  when b is not clear -> Stop\n" +                                          // 32
        "  when b is occupied  -> Approach\n" +                                      // 33
        "  otherwise           -> Clear\n" +                                         // 34
        "\n" +                                                                       // 35
        "pattern no-otherwise(b: block)\n" +                                         // 36
        "  when b is clear -> Clear\n" +                                             // 37
        "\n" +                                                                       // 38
        "pattern wide(a: block, b: block, c: block, d: block, e: block, f: block, g: block, h: block, i: block, j: block, k: block)\n" + // 39
        "  when a is occupied -> Stop\n" +                                           // 40
        "  otherwise          -> Clear\n" +                                          // 41
        "\n" +                                                                       // 42
        "pattern odd(b: block)\n" +                                                  // 43
        "  when b is occupied -> Stop\n" +                                           // 44
        "  otherwise          -> Odd\n" +                                            // 45
        "\n" +                                                                       // 46
        "pattern approach-reader(nextSignal)\n" +                                    // 47
        "  when nextSignal is Approach -> Approach\n" +                              // 48
        "  otherwise                   -> Clear\n";                                  // 49

    // A pattern with a slot no rule uses: a library warning, so it lives apart from TestBook.
    private const string SpareBook =
        "book \"Spare\"\n" +                                                         // 1
        "stop \"Stop\"\n" +                                                          // 2
        "aspects\n" +                                                                // 3
        "  Clear = top green, bottom red\n" +                                        // 4
        "  Stop  = top red,   bottom red\n" +                                        // 5
        "pattern unused-slot(next, spare)\n" +                                       // 6
        "  when next is occupied -> Stop\n" +                                        // 7
        "  otherwise             -> Clear\n";                                        // 8

    private const string OtherBook =
        "book \"Other\"\n" +
        "stop \"Halt\"\n" +
        "aspects\n" +
        "  Go   = top green\n" +
        "  Halt = top red\n";

    private const string UnsafeTurnoutBook =
        "book \"Unsafe\"\n" +                                                        // 1
        "stop \"Stop\"\n" +                                                          // 2
        "aspects\n" +                                                                // 3
        "  Clear = top green\n" +                                                    // 4
        "  Stop  = top red\n" +                                                      // 5
        "\n" +                                                                       // 6
        "pattern never-unknown(t, b)\n" +                                            // 7
        "  when t is thrown   -> Stop\n" +                                           // 8
        "  when b is occupied -> Stop\n" +                                           // 9
        "  otherwise          -> Clear\n" +                                          // 10
        "\n" +                                                                       // 11
        "pattern negated-first(t, b)\n" +                                            // 12
        "  when b is occupied     -> Stop\n" +                                       // 13
        "  when t is not normal   -> Clear\n" +                                      // 14
        "  when t is unknown      -> Stop\n" +                                       // 15
        "  otherwise              -> Clear\n" +                                      // 16
        "\n" +                                                                       // 17
        "pattern safe(t, b)\n" +                                                     // 18
        "  when t is unknown      -> Stop\n" +                                       // 19
        "  when not t is normal   -> Stop\n" +                                       // 20
        "  when b is occupied     -> Stop\n" +                                       // 21
        "  otherwise              -> Clear\n";                                       // 22

    // ---------------------------------------------------------------- helpers

    private static readonly IReadOnlyDictionary<string, int> TopBottomRgy = new Dictionary<string, int> { ["red"] = 1, ["yellow"] = 2, ["green"] = 3 };

    private static HeadConfig Lamps(string name, string? style = null, IReadOnlyDictionary<string, int>? lamps = null) =>
        new(name, "lamp-outputs", "sim", null, null, lamps ?? TopBottomRgy, Style: style);

    private static HeadConfig[] TwoHeads() => [Lamps("top"), Lamps("bottom")];

    private static MastConfig Mast(string id, string pattern, params (string Slot, string Value)[] slots) =>
        Mast(id, "Test", TwoHeads(), pattern, slots);

    private static MastConfig Mast(string id, string system, IReadOnlyList<HeadConfig> heads, string? pattern, params (string Slot, string Value)[] slots)
    {
        Dictionary<string, string>? rules = null;
        if (pattern != null)
        {
            rules = new Dictionary<string, string> { ["pattern"] = pattern };
            foreach (var (slot, value) in slots) rules[slot] = value;
        }

        return new MastConfig(id, system, heads, rules);
    }

    /// <summary>A layout with blocks A-E, turnout t1 (with feedback) and t2 (without), and the given masts.</summary>
    private static readonly string[] BlockIds = ["A", "B", "C", "D", "E"];

    private static RailwayConfig Layout(params MastConfig[] masts) => new()
    {
        Connections = [new ConnectionConfig { Name = "sim", Plugin = "Simulator" }],
        Sensors = BlockIds.Select((b, i) => new SensorConfig($"{b}-occ", "sim", i + 1, null)).ToArray(),
        Blocks = BlockIds.Select(b => new BlockConfig(b, [$"{b}-occ"])).ToArray(),
        Turnouts = [new TurnoutConfig("t1", "sim", 1, Feedback: "1:9"), new TurnoutConfig("t2", "sim", 2)],
        Signals = masts
    };

    private static RuleLibraryLoad Books(params string[] texts) =>
        RuleLibrary.FromTexts(texts.Select((t, i) => ($"book{i + 1}.rules", t)));

    private static (IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings) Check(RailwayConfig c, RuleLibraryLoad? load = null) =>
        RuleConfigChecker.Check(c, load ?? Books(TestBook));

    private static string Dump((IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings) r) =>
        "errors:\n  " + string.Join("\n  ", r.Errors) + "\nwarnings:\n  " + string.Join("\n  ", r.Warnings);

    private static ConnectionPluginRegistry Registry()
    {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return r;
    }

    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"dcc-rules-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void DeleteDir(string dir)
    {
        foreach (var file in Directory.GetFiles(dir)) File.Delete(file);
        Directory.Delete(dir);
    }

    // ---------------------------------------------------------------- the spec's layout

    [Test]
    public void Check_SpecExampleLayout_IsClean()
    {
        var path = Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "rules-layout.json");
        var check = ConfigValidator.Check(ConfigLoader.Load(path), Registry());

        Assert.Multiple(() =>
        {
            Assert.That(check.Errors, Is.Empty, string.Join("\n", check.Errors));
            Assert.That(check.Warnings, Is.Empty, string.Join("\n", check.Warnings));
        });
    }

    [Test]
    public void Check_CleanBindings_AreClean()
    {
        var r = Check(Layout(
            Mast("W", "block-signal", ("next", "A"), ("nextSignal", "X")),
            Mast("X", "turnout-signal", ("next", "B"), ("turnout", "t1"), ("diverging", "C"), ("nextSignal", "Y"), ("divSignal", "Z")),
            Mast("Y", "end-signal", ("next", "D")),
            Mast("Z", "end-signal", ("next", "E"))));

        Assert.That(r.Errors.Concat(r.Warnings), Is.Empty, Dump(r));
    }

    // ---------------------------------------------------------------- rule-book files and diagnostics

    [Test]
    public void Check_RuleBookFileMissing_IsError()
    {
        var dir = TempDir();
        try
        {
            var c = Layout() with { RuleBooks = ["missing.rules"], BaseDirectory = dir };
            var errors = ConfigValidator.Check(c, Registry()).Errors;

            Assert.That(errors, Has.Some.StartsWith("missing.rules:1:1: error: can't read rule book"), string.Join("\n", errors));
        }
        finally
        {
            DeleteDir(dir);
        }
    }

    [Test]
    public void Check_RuleBookFromConfigDirectory_IsLoaded()
    {
        var dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "test.rules"), TestBook);
            var c = Layout(Mast("Y", "end-signal", ("next", "D"))) with { RuleBooks = ["test.rules"], BaseDirectory = dir };
            var check = ConfigValidator.Check(c, Registry());

            Assert.That(check.Errors, Is.Empty, string.Join("\n", check.Errors));
        }
        finally
        {
            DeleteDir(dir);
        }
    }

    [Test]
    public void Check_RuleBookParseError_IsError()
    {
        var r = Check(Layout(), Books(TestBook + "pattern broken(b)\n  when b is -> Stop\n"));

        Assert.That(r.Errors, Has.Some.Match(@"^book1\.rules:51:\d+: error: "), Dump(r));
    }

    [Test]
    public void Check_RuleBookWarning_IsWarning()
    {
        // `spare` is never used: a library warning.
        var r = Check(Layout(), Books(TestBook, SpareBook));

        Assert.That(r.Warnings, Has.Some.EqualTo("book2.rules:6:1: warning: slot 'spare' of pattern 'unused-slot' is never used"), Dump(r));
    }

    [Test]
    public void Check_RuleBookDiagnostics_AreSortedByFileLineColumn()
    {
        var r = Check(Layout(), Books(
            "book \"B\"\nstop \"S\"\naspects\n  S = top red\npattern p(x, y)\n  when x is occupied -> Nope\n  otherwise -> S\n",
            "book \"A\"\naspects\n  S = top red\n"));

        var located = r.Errors.Concat(r.Warnings).Where(m => m.StartsWith("book")).ToList();
        var sorted = located.OrderBy(m => m.Split(':')[0], StringComparer.Ordinal)
                            .ThenBy(m => int.Parse(m.Split(':')[1]))
                            .ThenBy(m => int.Parse(m.Split(':')[2])).ToList();
        Assert.That(located.Count, Is.GreaterThanOrEqualTo(3), Dump(r));
        Assert.That(r.Errors.Where(m => m.StartsWith("book")), Is.EqualTo(sorted.Where(m => m.Contains(": error: "))), Dump(r));
        Assert.That(r.Warnings.Where(m => m.StartsWith("book")), Is.EqualTo(sorted.Where(m => m.Contains(": warning: "))), Dump(r));
    }

    // ---------------------------------------------------------------- systems and patterns

    [Test]
    public void Check_MastSystemUnknown_IsError()
    {
        var r = Check(Layout(Mast("m", "Nope", TwoHeads(), null)));

        Assert.That(r.Errors, Has.Member("signal 'm': unknown system 'Nope'"), Dump(r));
    }

    [Test]
    public void Check_MastSystemIsBook_IsClean()
    {
        var r = Check(Layout(Mast("m", "Test", TwoHeads(), null)));

        Assert.That(r.Errors, Is.Empty, Dump(r));
    }

    [Test]
    public void Check_SignalSystemSameIdAsBook_IsError()
    {
        var system = new SignalSystemConfig("Test", new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>>());
        var r = Check(Layout() with { SignalSystems = [system] });

        Assert.That(r.Errors, Has.Member("signal system 'Test' has the same id as rule book 'Test'"), Dump(r));
    }

    [Test]
    public void Check_RulesOnNonBookSystem_IsError()
    {
        var system = new SignalSystemConfig("plain", new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>>());
        var r = Check(Layout(Mast("m", "plain", TwoHeads(), "end-signal", ("next", "A"))) with { SignalSystems = [system] });

        Assert.That(r.Errors, Has.Member("signal 'm': rules need a rule-book system, but 'plain' is a signal system"), Dump(r));
    }

    [Test]
    public void Check_RulesPatternMissing_IsError()
    {
        var mast = new MastConfig("m", "Test", TwoHeads(), new Dictionary<string, string> { ["next"] = "A" });
        var r = Check(Layout(mast));

        Assert.That(r.Errors, Has.Member("signal 'm': rules have no 'pattern'"), Dump(r));
    }

    [Test]
    public void Check_RulesPatternNotInBook_IsError()
    {
        var r = Check(Layout(Mast("m", "nope", ("next", "A"))));

        Assert.That(r.Errors, Has.Member("signal 'm': pattern 'nope' is not in book 'Test'"), Dump(r));
    }

    // ---------------------------------------------------------------- slots

    [Test]
    public void Check_SlotNotBound_IsError()
    {
        var r = Check(Layout(Mast("m", "block-signal", ("next", "A"))));

        Assert.That(r.Errors, Has.Member("signal 'm': slot 'nextSignal' of pattern 'block-signal' is not bound"), Dump(r));
    }

    [Test]
    public void Check_UnusedSlotNotBound_IsError()
    {
        // `spare` is in the header but no rule uses it, so it has no kind; it must still be bound.
        var r = Check(Layout(Mast("m", "Spare", TwoHeads(), "unused-slot", ("next", "A"))), Books(TestBook, SpareBook));

        Assert.That(r.Errors, Has.Member("signal 'm': slot 'spare' of pattern 'unused-slot' is not bound"), Dump(r));
    }

    [Test]
    public void Check_UnusedSlotBoundToAnyEntity_IsClean()
    {
        var r = Check(Layout(Mast("m", "Spare", TwoHeads(), "unused-slot", ("next", "A"), ("spare", "t1"))), Books(TestBook, SpareBook));

        Assert.That(r.Errors, Is.Empty, Dump(r));
    }

    [Test]
    public void Check_UnusedSlotBoundToNothing_IsError()
    {
        var r = Check(Layout(Mast("m", "Spare", TwoHeads(), "unused-slot", ("next", "A"), ("spare", "zz"))), Books(TestBook, SpareBook));

        Assert.That(r.Errors, Has.Member("signal 'm': slot 'spare' is bound to 'zz', which is not a block, turnout or signal id"), Dump(r));
    }

    [Test]
    public void Check_UnknownSlotKey_IsError()
    {
        var r = Check(Layout(Mast("m", "end-signal", ("next", "A"), ("nxt", "B"))));

        Assert.That(r.Errors, Has.Member("signal 'm': 'nxt' is not a slot of pattern 'end-signal' (slots: next)"), Dump(r));
    }

    [Test]
    public void Check_SlotBoundToWrongKind_IsError()
    {
        var r = Check(Layout(
            Mast("m", "turnout-signal", ("next", "t1"), ("turnout", "A"), ("diverging", "C"), ("nextSignal", "B"), ("divSignal", "y")),
            Mast("y", "end-signal", ("next", "D"))));

        Assert.That(r.Errors, Is.SupersetOf(new[]
        {
            "signal 'm': slot 'next' is a block slot, but 't1' is not a block id",
            "signal 'm': slot 'turnout' is a turnout slot, but 'A' is not a turnout id",
            "signal 'm': slot 'nextSignal' is a signal slot, but 'B' is not a signal id"
        }), Dump(r));
    }

    [Test]
    public void Check_SignalSlotAspectNotInBoundBook_IsError()
    {
        // approach-reader tests nextSignal for Approach; signal o uses book Other, which has Go and Halt only.
        var o = Mast("o", "Other", [Lamps("top")], null);
        var r = Check(Layout(Mast("m", "approach-reader", ("nextSignal", "o")), o), Books(TestBook, OtherBook));

        Assert.That(r.Errors, Has.Member(
            "signal 'm': pattern 'approach-reader' tests slot 'nextSignal' for 'Approach' (line 48), but signal 'o' uses book 'Other', which has no such aspect"), Dump(r));
    }

    [Test]
    public void Check_SignalSlotBoundToNonBookMast_IsError()
    {
        var system = new SignalSystemConfig("plain", new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>>());
        var r = Check(Layout(Mast("m", "block-signal", ("next", "A"), ("nextSignal", "p")), Mast("p", "plain", TwoHeads(), null))
                      with { SignalSystems = [system] });

        Assert.That(r.Errors, Has.Member("signal 'm': slot 'nextSignal' is bound to signal 'p', whose system 'plain' is not a rule book"), Dump(r));
    }

    // ---------------------------------------------------------------- loops

    [Test]
    public void Check_SignalLoop_IsError()
    {
        var r = Check(Layout(
            Mast("A1", "block-signal", ("next", "A"), ("nextSignal", "B1")),
            Mast("B1", "block-signal", ("next", "B"), ("nextSignal", "C1")),
            Mast("C1", "block-signal", ("next", "C"), ("nextSignal", "A1"))));

        Assert.That(r.Errors, Has.Member("signals depend on each other in a loop: A1 -> B1 -> C1 -> A1"), Dump(r));
        Assert.That(r.Errors.Count(e => e.Contains("loop")), Is.EqualTo(1), Dump(r));
    }

    [Test]
    public void Check_SignalReadsItself_IsError()
    {
        var r = Check(Layout(Mast("A1", "block-signal", ("next", "A"), ("nextSignal", "A1"))));

        Assert.That(r.Errors, Has.Member("signals depend on each other in a loop: A1 -> A1"), Dump(r));
    }

    [Test]
    public void SignalDependencies_ListsTheMastsEachMastReads()
    {
        var c = Layout(
            Mast("W", "block-signal", ("next", "A"), ("nextSignal", "X")),
            Mast("X", "turnout-signal", ("next", "B"), ("turnout", "t1"), ("diverging", "C"), ("nextSignal", "Y"), ("divSignal", "Z")),
            Mast("Y", "end-signal", ("next", "D")),
            Mast("Z", "end-signal", ("next", "E")));

        var deps = SignalDependencies.Build(c, Books(TestBook).Library);

        Assert.Multiple(() =>
        {
            Assert.That(deps["W"], Is.EqualTo(new[] { "X" }));
            Assert.That(deps["X"], Is.EqualTo(new[] { "Y", "Z" }));
            Assert.That(deps["Y"], Is.Empty);
            Assert.That(deps["Z"], Is.Empty);
        });
    }

    // ---------------------------------------------------------------- heads

    [Test]
    public void Check_ReachableAspectUsesMissingHead_IsError()
    {
        var r = Check(Layout(Mast("m", "Test", [Lamps("top")], "end-signal", ("next", "A"))));

        Assert.That(r.Errors, Is.SupersetOf(new[]
        {
            "signal 'm': aspect 'Stop' uses head 'bottom', which the mast doesn't have",
            "signal 'm': aspect 'Clear' uses head 'bottom', which the mast doesn't have"
        }), Dump(r));
        Assert.That(r.Errors, Has.None.Contains("'Approach'"), Dump(r));    // end-signal can't show Approach
    }

    [Test]
    public void Check_SearchlightTwoLitColours_IsError()
    {
        var r = Check(Layout(Mast("m", "Test", [Lamps("top", "searchlight"), Lamps("bottom")], "odd", ("b", "A"))));

        Assert.That(r.Errors, Has.Member("signal 'm' head 'top': a searchlight shows one colour, but aspect 'Odd' lights red and yellow"), Dump(r));
    }

    [Test]
    public void Check_SearchlightUnreachableTwoLitAspect_IsClean()
    {
        // Odd is in the book, but end-signal never shows it.
        var r = Check(Layout(Mast("m", "Test", [Lamps("top", "searchlight"), Lamps("bottom")], "end-signal", ("next", "A"))));

        Assert.That(r.Errors.Concat(r.Warnings), Is.Empty, Dump(r));
    }

    [Test]
    public void Check_AspectDecoderMissingNumber_IsError()
    {
        var decoder = new HeadConfig("top", "aspect-decoder", "sim", 301, new Dictionary<string, int> { ["Stop"] = 0 }, null);
        var r = Check(Layout(Mast("m", "Test", [decoder, Lamps("bottom")], "end-signal", ("next", "A"))));

        Assert.That(r.Errors, Is.EqualTo(new[] { "signal 'm' head 'top': no mapping for aspect 'Clear'" }), Dump(r));
    }

    [Test]
    public void Check_AspectDecoderMissingStopNumber_IsError_EvenWhenNoRuleShowsStop()
    {
        // Every case is covered and no rule shows Stop, but the engine's fail-safe paths still send stop.
        const string book =
            "book \"NoStopRule\"\n" +
            "stop \"Stop\"\n" +
            "aspects\n" +
            "  Clear       = top green\n" +
            "  Restricting = top red + yellow\n" +
            "  Diverging   = top yellow\n" +
            "  Stop        = top red\n" +
            "pattern p(t)\n" +
            "  when t is unknown -> Restricting\n" +
            "  when t is normal  -> Clear\n" +
            "  otherwise         -> Diverging\n";
        var numbers = new Dictionary<string, int> { ["Clear"] = 1, ["Restricting"] = 2, ["Diverging"] = 3 };
        var decoder = new HeadConfig("top", "aspect-decoder", "sim", 301, numbers, null);
        var r = Check(Layout(Mast("m", "NoStopRule", [decoder], "p", ("t", "t1"))), Books(book));

        Assert.That(r.Errors, Is.EqualTo(new[] { "signal 'm' head 'top': no mapping for aspect 'Stop'" }), Dump(r));
    }

    [Test]
    public void Check_LampOutputsMissingLamp_IsError()
    {
        var r = Check(Layout(Mast("m", "Test", [Lamps("top", lamps: new Dictionary<string, int> { ["red"] = 1 }), Lamps("bottom")], "end-signal", ("next", "A"))));

        Assert.That(r.Errors, Is.EqualTo(new[] { "signal 'm' head 'top': no mapping for aspect 'Clear'" }), Dump(r));
    }

    [Test]
    public void Check_ThreeLightTwoLitColours_IsWarning()
    {
        var r = Check(Layout(Mast("m", "Test", TwoHeads(), "odd", ("b", "A"))));

        Assert.Multiple(() =>
        {
            Assert.That(r.Errors, Is.Empty, Dump(r));
            Assert.That(r.Warnings, Has.Member("signal 'm' head 'top': aspect 'Odd' lights two colours on one head (red and yellow)"), Dump(r));
        });
    }

    [Test]
    public void Check_UnknownStyle_IsError()
    {
        var r = Check(Layout(Mast("m", "Test", [Lamps("top", "spotlight"), Lamps("bottom")], null)));

        Assert.That(r.Errors, Has.Member("signal 'm' head 'top': style must be searchlight, got 'spotlight'"), Dump(r));
    }

    // ---------------------------------------------------------------- generated-table findings

    [Test]
    public void Check_UnreachableRule_IsWarning_OncePerPattern()
    {
        var r = Check(Layout(Mast("m", "shadowed", ("b", "A")), Mast("n", "shadowed", ("b", "B"))));

        Assert.That(r.Warnings.Where(w => w.Contains("never fire")), Is.EqualTo(new[]
        {
            "book1.rules:33:3: warning: pattern 'shadowed': this rule can never fire: an earlier rule always matches first"
        }), Dump(r));
    }

    [Test]
    public void Check_UncoveredCases_IsWarning_OncePerPattern()
    {
        var r = Check(Layout(Mast("m", "no-otherwise", ("b", "A")), Mast("n", "no-otherwise", ("b", "B"))));

        Assert.That(r.Warnings.Where(w => w.Contains("no rule")), Is.EqualTo(new[]
        {
            "book1.rules:36:1: warning: pattern 'no-otherwise': some cases match no rule and show Stop: b=occupied/?"
        }), Dump(r));
    }

    [Test]
    public void Check_TableTooLarge_IsWarning_OncePerPattern()
    {
        string[] blocks = ["A", "B", "C", "D", "E", "A", "B", "C", "D", "E", "A"];
        var slots = "abcdefghijk".Select((s, i) => (s.ToString(), blocks[i])).ToArray();
        var r = Check(Layout(Mast("m", "wide", slots), Mast("n", "wide", slots)));

        Assert.That(r.Warnings.Where(w => w.Contains("too many")), Is.EqualTo(new[]
        {
            $"book1.rules:39:1: warning: pattern 'wide': too many combinations to check (more than {RuleTable.MaxCombinations}); its reachable aspects, unreachable rules and uncovered cases were not checked"
        }), Dump(r));
    }

    [Test]
    public void Check_TableTooLarge_ChecksHeadsForEveryAspect()
    {
        string[] blocks = ["A", "B", "C", "D", "E", "A", "B", "C", "D", "E", "A"];
        var slots = "abcdefghijk".Select((s, i) => (s.ToString(), blocks[i])).ToArray();
        var r = Check(Layout(Mast("m", "Test", [Lamps("top", "searchlight"), Lamps("bottom")], "wide", slots)));

        // wide only ever shows Stop or Clear, but its table is too large to tell, so every aspect counts.
        Assert.That(r.Errors, Has.Member("signal 'm' head 'top': a searchlight shows one colour, but aspect 'Odd' lights red and yellow"), Dump(r));
    }

    // ---------------------------------------------------------------- turnouts

    [Test]
    public void Check_TurnoutNeverTestedForUnknown_IsWarning()
    {
        var r = Check(Layout(), Books(UnsafeTurnoutBook));

        Assert.That(r.Warnings, Has.Member(
            "book1.rules:7:1: warning: pattern 'never-unknown': turnout slot 't' has no top-level `is unknown` rule: an unknown turnout falls through to the later rules (start with `when t is unknown -> Stop`)"),
            Dump(r));
    }

    [Test]
    public void Check_TurnoutTestedNegatedBeforeUnknown_IsWarning()
    {
        var r = Check(Layout(), Books(UnsafeTurnoutBook));

        Assert.Multiple(() =>
        {
            Assert.That(r.Warnings, Has.Member(
                "book1.rules:14:8: warning: pattern 'negated-first': turnout slot 't' tested negated at line 14 before any `is unknown` test: an unknown turnout matches it"),
                Dump(r));
            Assert.That(r.Warnings, Has.None.Contains("pattern 'safe'"), Dump(r));
        });
    }

    private const string GuardBook =
        "book \"Guards\"\n" +                                                        // 1
        "stop \"Stop\"\n" +                                                          // 2
        "aspects\n" +                                                                // 3
        "  Clear = top green\n" +                                                    // 4
        "  Stop  = top red\n" +                                                      // 5
        "pattern and-guard(t: turnout, b: block)\n" +                                // 6
        "  when t is unknown and b is occupied -> Stop\n" +                          // 7
        "  when t is not normal                -> Clear\n" +                         // 8
        "  otherwise                           -> Stop\n" +                          // 9
        "pattern nested-guard(t: turnout, b: block)\n" +                             // 10
        "  when b is occupied\n" +                                                   // 11
        "    when t is unknown -> Stop\n" +                                          // 12
        "  when t is not normal -> Clear\n" +                                        // 13
        "  otherwise            -> Stop\n" +                                         // 14
        "pattern or-guard(t: turnout, b: block)\n" +                                 // 15
        "  when t is not normal or t is unknown -> Stop\n" +                         // 16
        "  when b is occupied                   -> Stop\n" +                         // 17
        "  when t is not thrown                 -> Clear\n" +                        // 18
        "  otherwise                            -> Stop\n" +                         // 19
        "table table-and-guard(t: turnout, b: block)\n" +                            // 20
        "  t       | b        | aspect\n" +                                          // 21
        "  unknown | occupied | Stop\n" +                                            // 22
        "  !normal | -        | Clear\n" +                                           // 23
        "  -       | -        | Stop\n" +                                            // 24
        "table table-guard(t: turnout, b: block)\n" +                                // 25
        "  t       | b        | aspect\n" +                                          // 26
        "  unknown | -        | Stop\n" +                                            // 27
        "  !normal | -        | Clear\n" +                                           // 28
        "  -       | -        | Stop\n";                                             // 29

    [Test]
    public void Check_TurnoutUnknownGuardAndedWithMore_DoesNotCount_IsWarning()
    {
        var r = Check(Layout(), Books(GuardBook));

        Assert.That(r.Warnings, Has.Member(
            "book1.rules:8:8: warning: pattern 'and-guard': turnout slot 't' tested negated at line 8 before any `is unknown` test: an unknown turnout matches it"),
            Dump(r));
    }

    [Test]
    public void Check_TurnoutUnknownGuardNestedInGroup_DoesNotCount_IsWarning()
    {
        var r = Check(Layout(), Books(GuardBook));

        Assert.That(r.Warnings, Has.Member(
            "book1.rules:13:8: warning: pattern 'nested-guard': turnout slot 't' tested negated at line 13 before any `is unknown` test: an unknown turnout matches it"),
            Dump(r));
    }

    [Test]
    public void Check_TurnoutNegatedOrUnknownInGuard_IsClean()
    {
        var r = Check(Layout(), Books(GuardBook));

        Assert.That(r.Warnings, Has.None.Contains("pattern 'or-guard'"), Dump(r));
    }

    [Test]
    public void Check_TurnoutTableGuardWithOtherCell_DoesNotCount_IsWarning()
    {
        var r = Check(Layout(), Books(GuardBook));

        Assert.Multiple(() =>
        {
            Assert.That(r.Warnings, Has.Some.Contains("pattern 'table-and-guard': turnout slot 't' tested negated at line 23"), Dump(r));
            Assert.That(r.Warnings, Has.None.Contains("pattern 'table-guard'"), Dump(r));
        });
    }

    private const string GroupGuardBook =
        "book \"GroupGuards\"\n" +                                                   // 1
        "stop \"Stop\"\n" +                                                          // 2
        "aspects\n" +                                                                // 3
        "  Clear     = top green\n" +                                                // 4
        "  Diverging = top yellow\n" +                                               // 5
        "  Stop      = top red\n" +                                                  // 6
        "pattern guardgroup(t, b)\n" +                                               // 7
        "  when t is unknown\n" +                                                    // 8
        "    when b is occupied -> Stop\n" +                                         // 9
        "  when t is not normal -> Diverging\n" +                                    // 10
        "  otherwise -> Clear\n" +                                                   // 11
        "pattern closed-group(t, b)\n" +                                             // 12
        "  when t is unknown\n" +                                                    // 13
        "    when b is occupied -> Stop\n" +                                         // 14
        "    otherwise -> Stop\n" +                                                  // 15
        "  when t is not normal -> Diverging\n" +                                    // 16
        "  otherwise -> Clear\n" +                                                   // 17
        "pattern nested-closed(t, b)\n" +                                            // 18
        "  when t is unknown\n" +                                                    // 19
        "    when b is occupied\n" +                                                 // 20
        "      otherwise -> Stop\n" +                                                // 21
        "  when t is not normal -> Diverging\n" +                                    // 22
        "  otherwise -> Clear\n";                                                    // 23

    [Test]
    public void Check_TurnoutUnknownGroupThatCanFallThrough_DoesNotCount_IsWarning()
    {
        var r = Check(Layout(), Books(GroupGuardBook));

        Assert.Multiple(() =>
        {
            Assert.That(r.Warnings, Has.Member(
                "book1.rules:7:1: warning: pattern 'guardgroup': turnout slot 't' has no top-level `is unknown` rule: an unknown turnout falls through to the later rules (start with `when t is unknown -> Stop`)"),
                Dump(r));
            Assert.That(r.Warnings, Has.Member(
                "book1.rules:10:8: warning: pattern 'guardgroup': turnout slot 't' tested negated at line 10 before any `is unknown` test: an unknown turnout matches it"),
                Dump(r));
            // A nested group's otherwise doesn't close the guard: that group itself can fall through.
            Assert.That(r.Warnings, Has.Some.Contains("pattern 'nested-closed': turnout slot 't' has no top-level `is unknown` rule"), Dump(r));
        });
    }

    [Test]
    public void Check_TurnoutUnknownGroupWithOtherwise_IsClean()
    {
        var r = Check(Layout(), Books(GroupGuardBook));

        Assert.That(r.Warnings, Has.None.Contains("pattern 'closed-group'"), Dump(r));
    }

    [Test]
    public void Check_TurnoutNegatedInTable_IsWarning()
    {
        var book =
            "book \"T\"\nstop \"Stop\"\naspects\n  Clear = top green\n  Stop = top red\n" +   // 1-5
            "table p(t: turnout, b: block)\n" +                                               // 6
            "  t       | b        | aspect\n" +                                               // 7
            "  !thrown | clear    | Clear\n" +                                                // 8
            "  unknown | -        | Stop\n" +                                                 // 9
            "  -       | -        | Stop\n";                                                  // 10
        var r = Check(Layout(), Books(book));

        Assert.That(r.Warnings, Has.Some.Contains("turnout slot 't' tested negated at line 8 before any `is unknown` test"), Dump(r));
    }

    [Test]
    public void Check_BoundTurnoutWithoutFeedback_IsWarning()
    {
        var r = Check(Layout(
            Mast("X", "turnout-signal", ("next", "B"), ("turnout", "t2"), ("diverging", "C"), ("nextSignal", "Y"), ("divSignal", "Y")),
            Mast("Y", "end-signal", ("next", "D"))));

        Assert.Multiple(() =>
        {
            Assert.That(r.Errors, Is.Empty, Dump(r));
            Assert.That(r.Warnings, Is.EqualTo(new[]
            {
                "turnout 't2' is bound to signal rules but has no feedback: throws from handhelds or local buttons won't be seen"
            }), Dump(r));
        });
    }

    [Test]
    public void Check_UnboundTurnoutWithoutFeedback_NoWarning()
    {
        // t2 has no feedback but no rule reads it.
        var r = Check(Layout(Mast("Y", "end-signal", ("next", "D"))));

        Assert.That(r.Warnings, Has.None.Contains("t2"), Dump(r));
    }

    // ---------------------------------------------------------------- the service

    [Test]
    public void Service_RuleBookWithErrors_RefusesToStart()
    {
        var dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "bad.rules"), "book \"Bad\"\naspects\n  Stop = top red\n");     // no stop line
            var c = Layout() with { RuleBooks = ["bad.rules"], BaseDirectory = dir };

            var ex = Assert.Throws<InvalidOperationException>(() => _ = new RailwayService(c, Registry(), Logger.None));
            Assert.That(ex!.Message, Does.Contain("bad.rules:1:1: error: book 'Bad' has no 'stop' line"));
        }
        finally
        {
            DeleteDir(dir);
        }
    }

    [Test]
    public async Task Service_MastWithBookSystem_ShowsBookAspect()
    {
        var dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "test.rules"), TestBook);
            var c = Layout(Mast("m", "Test", TwoHeads(), null)) with { RuleBooks = ["test.rules"], BaseDirectory = dir };
            await using var service = new RailwayService(c, Registry(), Logger.None, new Fakes.CountingTimeProvider());
            await service.StartAsync().WaitAsync(TimeSpan.FromSeconds(2));

            await service.SetSignalAsync("m", "medium to clear").WaitAsync(TimeSpan.FromSeconds(2));
            Assert.That(service.State.Mast("m"), Is.EqualTo("Medium to Clear"));

            await service.SetSignalAsync("m", "Stop").WaitAsync(TimeSpan.FromSeconds(2));
            await service.SetSignalAsync("m", " medium  TO   clear ").WaitAsync(TimeSpan.FromSeconds(2));    // whitespace collapsed
            Assert.That(service.State.Mast("m"), Is.EqualTo("Medium to Clear"));
        }
        finally
        {
            DeleteDir(dir);
        }
    }

    [Test]
    public async Task Service_AspectDecoderKey_MatchesAspectLoosely()
    {
        var dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "test.rules"), TestBook);
            // Every aspect is mapped (the service refuses a missing mapping); the keys differ from the book only in case and spacing.
            var numbers = new Dictionary<string, int>
            {
                ["CLEAR"] = 0, ["approach"] = 1, ["Medium to   Approach"] = 2, ["medium  TO clear"] = 3, [" stop "] = 4, ["odd"] = 5
            };
            var decoder = new HeadConfig("top", "aspect-decoder", "sim", 301, numbers, null);
            var c = Layout(Mast("m", "Test", [decoder, Lamps("bottom")], null)) with { RuleBooks = ["test.rules"], BaseDirectory = dir };
            await using var service = new RailwayService(c, Registry(), Logger.None, new Fakes.CountingTimeProvider());
            await service.StartAsync().WaitAsync(TimeSpan.FromSeconds(2));
            var sent = new List<byte>();
            service.EventRaised += (_, e) => { if (e is DCCRailway.Controller.Connections.Events.SignalAspectSent a) lock (sent) sent.Add(a.Aspect); };

            await service.SetSignalAsync("m", "Medium to Clear").WaitAsync(TimeSpan.FromSeconds(2));

            lock (sent) Assert.That(sent, Is.EqualTo(new byte[] { 3 }));
        }
        finally
        {
            DeleteDir(dir);
        }
    }

    [Test]
    public void Check_AspectDecoderKey_MatchesAspectLoosely_IsClean()
    {
        // Every aspect is reachable (no rules); each key differs from the book's spelling only in case and spacing.
        var numbers = new Dictionary<string, int>
        {
            ["CLEAR"] = 0, ["approach"] = 1, ["medium  to  clear"] = 2, ["Medium to   Approach"] = 3, [" stop "] = 4, ["odd"] = 5
        };
        var decoder = new HeadConfig("top", "aspect-decoder", "sim", 301, numbers, null);
        var r = Check(Layout(Mast("m", "Test", [decoder, Lamps("bottom")], null)));

        Assert.That(r.Errors, Is.Empty, Dump(r));
    }
}
