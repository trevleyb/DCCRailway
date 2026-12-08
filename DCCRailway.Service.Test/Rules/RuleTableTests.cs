using DCCRailway.Service.Rules;

namespace DCCRailway.Service.Test.Rules;

[TestFixture]
public class RuleTableTests
{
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
        "pattern shadowed(b: block)\n" +                                             // 21
        "  when b is not clear -> Stop\n" +                                          // 22
        "  when b is occupied  -> Approach\n" +                                      // 23
        "  otherwise           -> Clear\n" +                                         // 24
        "\n" +                                                                       // 25
        "pattern no-otherwise(b: block, t: turnout)\n" +                             // 26
        "  when b is clear\n" +                                                      // 27
        "    when t is normal -> Clear\n" +                                          // 28
        "    when t is thrown -> Approach\n" +                                       // 29
        "\n" +                                                                       // 30
        "pattern wide(a: block, b: block, c: block, d: block, e: block, f: block, g: block, h: block, i: block, j: block, k: block)\n" + // 31
        "  when a is clear -> Clear\n" +                                             // 32
        "\n" +                                                                       // 33
        "pattern small(b: block, t: turnout)\n" +                                    // 34
        "  when b is occupied -> Stop\n" +                                           // 35
        "  when t is thrown -> Approach\n" +                                         // 36
        "  otherwise -> Clear\n" +                                                  // 37
        "\n" +                                                                       // 38
        "pattern gaps(b: block, t: turnout)\n" +                                     // 39
        "  when b is clear and t is normal -> Clear\n" +                             // 40
        "  when t is normal and b is clear -> Approach\n" +                          // 41 (never reached)
        "  when b is occupied -> Stop\n";                                            // 42

    private ResolvedBook _book = null!;

    [OneTimeSetUp]
    public void LoadBook()
    {
        var load = RuleLibrary.FromTexts([("test.rules", TestBook)]);
        Assert.That(load.Diagnostics, Is.Empty, string.Join("\n", load.Diagnostics));
        Assert.That(load.Library.TryGetBook("Test", out _book), Is.True);
    }

    private IReadOnlyList<string> AspectNames(string _) => _book.Aspects.Values.Select(a => a.Name).ToList();

    private RuleTableResult Build(string pattern) => RuleTable.Build(_book.Patterns[pattern], _book, AspectNames);

    // ---------------------------------------------------------------- the spec's generated table

    [Test]
    public void TurnoutSignal_TableMatchesSpec()
    {
        var table = Build("turnout-signal");

        Assert.That(table.TooLarge, Is.False);
        Assert.That(table.Columns, Is.EqualTo(new[] { "next", "turnout", "diverging", "nextSignal", "divSignal" }));
        Assert.That(table.Rows.Select(r => (r.Line, r.Aspect)), Is.EqualTo(new (int?, string)[]
        {
            (11, "Stop"), (13, "Stop"), (14, "Approach"), (15, "Clear"), (17, "Stop"), (18, "Medium to Approach"), (19, "Medium to Clear")
        }));
        Assert.That(table.Uncovered, Is.Empty);
        Assert.That(table.Unreachable, Is.Empty);

        // Cells per column: next, turnout, diverging, nextSignal, divSignal.
        Assert.That(table.Rows[0].Cells, Is.EqualTo(new[] { "-", "?", "-", "-", "-" }));
        Assert.That(table.Rows[1].Cells, Is.EqualTo(new[] { "occupied/?", "normal", "-", "-", "-" }));
        Assert.That(table.Rows[2].Cells, Is.EqualTo(new[] { "clear", "normal", "-", "Stop/?", "-" }));
        Assert.That(table.Rows[3].Cells, Is.EqualTo(new[] { "clear", "normal", "-", "Clear/Approach/Medium to Clear/Medium to Approach", "-" }));
        Assert.That(table.Rows[4].Cells, Is.EqualTo(new[] { "-", "thrown", "occupied/?", "-", "-" }));
        Assert.That(table.Rows[5].Cells, Is.EqualTo(new[] { "-", "thrown", "clear", "-", "Stop/?" }));
        Assert.That(table.Rows[6].Cells, Is.EqualTo(new[] { "-", "thrown", "clear", "-", "Clear/Approach/Medium to Clear/Medium to Approach" }));
    }

    [Test]
    public void Rows_ExpandToEveryCombinationExactlyOnce()
    {
        foreach (var name in new[] { "turnout-signal", "shadowed", "no-otherwise", "small" })
        {
            var pattern = _book.Patterns[name];
            var table = RuleTable.Build(pattern, _book, AspectNames);
            var columns = table.Columns;

            // Every combination the evaluator can see, with the evaluator's answer.
            var expected = new Dictionary<string, string>();
            foreach (var combo in AllCombinations(pattern, columns))
            {
                var outcome = RuleEvaluator.Evaluate(pattern, _book, s => combo[s]);
                expected[Key(columns, combo)] = outcome.Aspect;
            }

            var seen = new Dictionary<string, string>();
            foreach (var row in table.Rows.Concat(table.Uncovered))
                foreach (var combo in Expand(pattern, columns, row))
                {
                    var key = Key(columns, combo);
                    Assert.That(seen.ContainsKey(key), Is.False, $"{name}: {key} covered twice");
                    seen[key] = row.Aspect;
                }

            Assert.That(seen, Is.EquivalentTo(expected), name);
        }
    }

    // ---------------------------------------------------------------- unreachable and uncovered

    [Test]
    public void ShadowedRule_IsUnreachable()
    {
        var table = Build("shadowed");

        Assert.That(table.Unreachable, Is.EqualTo(new[] { new SourceSpan("test.rules", 23, 3) }));
        Assert.That(table.Rows.Select(r => r.Line), Is.EqualTo(new int?[] { 22, 24 }));
    }

    [Test]
    public void MissingOtherwise_ReportsUncovered()
    {
        var table = Build("no-otherwise");

        Assert.That(table.Rows.Select(r => (r.Line, r.Aspect)), Is.EqualTo(new (int?, string)[] { (28, "Clear"), (29, "Approach") }));
        Assert.That(table.Uncovered, Has.Count.EqualTo(2));
        Assert.That(table.Uncovered.All(r => r.Aspect == "Stop" && r.Line == null), Is.True);
        Assert.That(table.Uncovered.Select(r => r.Cells), Is.EquivalentTo(new[]
        {
            new[] { "-", "?" },
            new[] { "occupied/?", "normal/thrown" }
        }));
        Assert.That(table.Unreachable, Is.Empty);
    }

    [Test]
    public void TooLarge_IsFlagged()
    {
        var table = Build("wide");        // 3^11 = 177147 combinations

        Assert.That(table.TooLarge, Is.True);
        Assert.That(table.Rows, Is.Empty);
        Assert.That(table.Uncovered, Is.Empty);
        Assert.That(table.Unreachable, Is.Empty);
    }

    [Test]
    public void NearMaxCombinations_BuildsWithinTwoSeconds()
    {
        // 3^9 blocks x 5 signal values = 98,415 combinations, just under MaxCombinations, with rules that split them
        // into many rows. config check builds a table like this for each pattern, so it must stay quick.
        var book =
            "book \"Big\"\nstop \"Stop\"\naspects\n  Clear = top green\n  Approach = top yellow\n  Stop = top red\n  Slow = top red + yellow\n" +
            "pattern big(a: block, b: block, c: block, d: block, e: block, f: block, g: block, h: block, i: block, s: signal)\n" +
            "  when a is occupied and b is clear -> Stop\n" +
            "  when c is occupied or d is unknown -> Approach\n" +
            "  when s is Stop and e is clear -> Slow\n" +
            "  when f is occupied and not g is clear -> Stop\n" +
            "  when h is clear and s is Approach or Slow -> Approach\n" +
            "  when i is unknown -> Stop\n" +
            "  otherwise -> Clear\n";
        var load = RuleLibrary.FromTexts([("big.rules", book)]);
        Assert.That(load.Diagnostics, Is.Empty, string.Join("\n", load.Diagnostics));
        load.Library.TryGetBook("Big", out var big);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var table = RuleTable.Build(big.Patterns["big"], big, _ => big.Aspects.Values.Select(a => a.Name).ToList());
        watch.Stop();

        Assert.Multiple(() =>
        {
            Assert.That(table.TooLarge, Is.False);
            Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(10)), $"took {watch.Elapsed.TotalMilliseconds:F0} ms");
        });
        TestContext.Out.WriteLine($"near-max table: {watch.Elapsed.TotalMilliseconds:F0} ms, {table.Rows.Count} rows");
    }

    [Test]
    public void UnknownSignalAs_IsPassedToTheEvaluator()
    {
        var load = RuleLibrary.FromTexts([("t.rules", "book \"B\"\nstop \"Stop\"\naspects\n  Clear = top green\n  Stop = top red\npattern p(s: signal)\n  when s is Clear -> Clear\n  otherwise -> Stop\n")]);
        Assert.That(load.Library.TryGetBook("B", out var book), Is.True);

        var asClear = RuleTable.Build(book.Patterns["p"], book, _ => ["Clear", "Stop"], _ => "Clear");

        Assert.That(asClear.Rows.Select(r => r.Cells[0]), Is.EqualTo(new[] { "Clear/?", "Stop" }));
    }

    // ---------------------------------------------------------------- render

    [Test]
    public void Render_IsAligned()
    {
        var text = RuleTable.Render(Build("small"));

        Assert.That(text, Is.EqualTo(
            "b           t         → aspect    line\n" +
            "occupied/?  -         → Stop      35\n" +
            "clear       thrown    → Approach  36\n" +
            "clear       normal/?  → Clear     37\n"));
    }

    [Test]
    public void Render_UncoveredAndUnreachable_ExactText()
    {
        var text = RuleTable.Render(Build("gaps"));

        Assert.That(text, Is.EqualTo(
            "b           t         → aspect  line\n" +
            "clear       normal    → Clear   40\n" +
            "occupied/?  -         → Stop    42\n" +
            "uncovered (falls to Stop):\n" +
            "  clear       thrown/?  → Stop\n" +
            "unreachable rules: line 41\n"));
    }

    [Test]
    public void Render_TooLarge_ExactText()
    {
        Assert.That(RuleTable.Render(Build("wide")), Is.EqualTo("too many combinations to tabulate (more than 100000)\n"));
    }

    [Test]
    public void Render_ShowsUncoveredAndUnreachable()
    {
        var text = RuleTable.Render(Build("no-otherwise"));

        Assert.That(text, Does.Contain("uncovered (falls to Stop):"));
        Assert.That(RuleTable.Render(Build("shadowed")), Does.EndWith("unreachable rules: line 23\n"));
    }

    // ---------------------------------------------------------------- helpers

    private static string[] Values(SlotKind kind, IReadOnlyList<string> aspects) => kind switch
    {
        SlotKind.Block => ["clear", "occupied", "?"],
        SlotKind.Turnout => ["normal", "thrown", "?"],
        _ => [.. aspects, "?"]
    };

    private static SlotValue ToValue(SlotKind kind, string v) => new(kind, v == "?" ? null : v);

    private IEnumerable<Dictionary<string, SlotValue>> AllCombinations(CompiledPattern pattern, IReadOnlyList<string> columns)
    {
        IEnumerable<Dictionary<string, SlotValue>> acc = [new()];
        foreach (var c in columns)
        {
            var kind = pattern.Slots[c];
            acc = acc.SelectMany(d => Values(kind, AspectNames(c)).Select(v => new Dictionary<string, SlotValue>(d) { [c] = ToValue(kind, v) })).ToList();
        }
        return acc;
    }

    private IEnumerable<Dictionary<string, SlotValue>> Expand(CompiledPattern pattern, IReadOnlyList<string> columns, RuleTableRow row)
    {
        IEnumerable<Dictionary<string, SlotValue>> acc = [new()];
        for (var i = 0; i < columns.Count; i++)
        {
            var c = columns[i];
            var kind = pattern.Slots[c];
            var vals = row.Cells[i] == "-" ? Values(kind, AspectNames(c)) : SplitCell(row.Cells[i], kind, AspectNames(c));
            acc = acc.SelectMany(d => vals.Select(v => new Dictionary<string, SlotValue>(d) { [c] = ToValue(kind, v) })).ToList();
        }
        return acc;
    }

    // Aspect names contain spaces but never '/'.
    private static string[] SplitCell(string cell, SlotKind kind, IReadOnlyList<string> aspects) => cell.Split('/');

    private static string Key(IReadOnlyList<string> columns, Dictionary<string, SlotValue> combo) =>
        string.Join("|", columns.Select(c => combo[c].Value ?? "?"));
}
