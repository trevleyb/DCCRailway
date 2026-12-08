using DCCRailway.Cli;
using DCCRailway.Cli.Shell;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using Serilog.Core;
using Spectre.Console;
using Spectre.Console.Rendering;
using Spectre.Console.Testing;

namespace DCCRailway.Service.Test;

[TestFixture]
public class CliTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private static string Sample(string name) => Path.Combine(AppContext.BaseDirectory, "Samples", name);

    private static async Task<RailwayService> StartSample() {
        var registry = new ConnectionPluginRegistry(Logger.None);
        registry.Register(typeof(SimulatorFactory));
        var service = new RailwayService(ConfigLoader.Load(Sample("simulator.json")), registry, Logger.None);
        await service.StartAsync().WaitAsync(Wait);
        return service;
    }

    // ---- parser ------------------------------------------------------------------------------

    [Test]
    public void Parse_LocoSpeedWithDirection() =>
        Assert.That(ShellCommandParser.Parse("loco gp9 speed 40 rev"), Is.EqualTo(new LocoSpeedCommand("gp9", 40, DCCDirection.Reverse)));

    [Test]
    public void Parse_Turnout() =>
        Assert.That(ShellCommandParser.Parse("turnout yard-1 thrown"), Is.EqualTo(new TurnoutCommand("yard-1", DCCTurnoutState.Thrown)));

    [Test]
    public void Parse_SignalByAspectName() =>
        Assert.That(ShellCommandParser.Parse("signal s3 Approach"), Is.EqualTo(new SignalCommand("s3", "Approach")));

    [Test]
    public void Parse_RawSignalAspect() =>
        Assert.That(ShellCommandParser.Parse("signal sim:301 aspect 5"), Is.EqualTo(new RawAspectCommand("sim:301", 5)));

    [TestCase(true, "block block-1 occupied")]
    [TestCase(false, "block block-1 clear")]
    [TestCase(null, "block block-1 unknown")]
    public void EventFormatter_BlockChanged_ThreeStates(bool? occupied, string expected) =>
        Assert.That(EventFormatter.Describe(new BlockChanged("block-1", occupied)), Is.EqualTo(expected));

    [Test]
    public void Parse_SimBlock() =>
        Assert.That(ShellCommandParser.Parse("sim block block-1 occupied"), Is.EqualTo(new SimBlockCommand("block-1", true)));

    [Test]
    public void Parse_EStopWithPower() =>
        Assert.That(ShellCommandParser.Parse("estop --power"), Is.EqualTo(new EStopCommand(true)));

    [Test]
    public void Parse_BadSpeed_ThrowsWithUsage() {
        var ex = Assert.Throws<FormatException>(() => ShellCommandParser.Parse("loco 3 speed fast"));
        Assert.That(ex!.Message, Does.Contain("usage: loco <id|addr> speed <0-126> [fwd|rev]"));
    }

    // ---- runner ------------------------------------------------------------------------------

    [Test]
    public async Task Execute_WrongKind_PrintsErrorAndContinues() {
        await using var service = await StartSample();
        var console = new TestConsole();
        var runner = new ShellRunner(service, console);

        var keepGoing = await runner.ExecuteAsync("turnout platform thrown", CancellationToken.None).WaitAsync(Wait);

        Assert.That(keepGoing, Is.True);
        Assert.That(console.Output, Does.Contain("error: 'platform' is a light, not a turnout"));
    }

    [Test]
    public async Task Execute_SpeedOutOfRange_PrintsError() {
        await using var service = await StartSample();
        var console = new TestConsole();
        var runner = new ShellRunner(service, console);

        var keepGoing = await runner.ExecuteAsync("loco 3 speed 200", CancellationToken.None).WaitAsync(Wait);

        Assert.That(keepGoing, Is.True);
        Assert.That(console.Output, Does.Contain("error: "));
        Assert.That(console.Output, Does.Contain("0-126"));
        Assert.That(console.Output, Does.Not.Contain("   at "), "no stack trace");
    }

    [Test]
    public async Task Execute_Quit_ReturnsFalse() {
        await using var service = await StartSample();
        var runner = new ShellRunner(service, new TestConsole());

        Assert.That(await runner.ExecuteAsync("quit", CancellationToken.None).WaitAsync(Wait), Is.False);
    }

    [Test]
    public async Task Execute_Watch_PrintsEventsUntilEnter() {
        await using var service = await StartSample();
        var console = new SharedConsole();
        var enter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new ShellRunner(service, console, _ => enter.Task);

        var watching = runner.ExecuteAsync("watch", CancellationToken.None);
        await WaitForOutput(console, "watching events");
        await service.SetSimBlockAsync("block-1", true);
        await WaitForOutput(console, "block block-1 occupied");
        enter.SetResult();

        Assert.That(await watching.WaitAsync(Wait), Is.True);
        var before = console.Output;
        await service.SetSimBlockAsync("block-1", false);
        await Task.Delay(50);
        Assert.That(console.Output, Is.EqualTo(before), "nothing printed after Enter");
    }

    [Test]
    public async Task EventFeed_PrintsServiceEventsNotSensors() {
        await using var service = await StartSample();
        var console = new SharedConsole();
        var runner = new ShellRunner(service, console);
        using var stop = new CancellationTokenSource();

        var feed = runner.RunEventFeedAsync(stop.Token);
        await service.SetSimBlockAsync("block-1", true);
        await WaitForOutput(console, "  block block-1 occupied");
        await stop.CancelAsync();
        await feed.WaitAsync(Wait);

        Assert.That(console.Output, Does.Not.Contain("  sensor "), "sensor events only in watch");
        var before = console.Output;
        await service.SetSimBlockAsync("block-1", false);
        await Task.Delay(50);
        Assert.That(console.Output, Is.EqualTo(before), "nothing printed after the feed stops");
    }

    [Test]
    public async Task EventFeed_PausedDuringWatch_NoDuplicates() {
        await using var service = await StartSample();
        var console = new SharedConsole();
        var enter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new ShellRunner(service, console, _ => enter.Task);
        using var stop = new CancellationTokenSource();

        var feed = runner.RunEventFeedAsync(stop.Token);
        var watching = runner.ExecuteAsync("watch", CancellationToken.None);
        await WaitForOutput(console, "watching events");
        await service.SetSimBlockAsync("block-1", true);
        await WaitForOutput(console, "  block block-1 occupied");
        await Task.Delay(50);
        enter.SetResult();
        await watching.WaitAsync(Wait);
        await stop.CancelAsync();
        await feed.WaitAsync(Wait);

        Assert.That(console.Output.Split("  block block-1 occupied").Length - 1, Is.EqualTo(1), console.Output);
    }

    [Test]
    public async Task Run_Interactive_WithFeed_QuitsCleanly() {
        var console = new TestConsole();
        var env = new CliEnvironment { Console = console, Input = new LineSource(new StringReader("sim block block-1 occupied\nstatus\nquit\n")) };

        var code = await CliApp.RunAsync(["run", Sample("simulator.json")], env).WaitAsync(Wait);

        Assert.That(code, Is.EqualTo(0), console.Output);
        Assert.That(console.Output, Does.Contain("block block-1 occupied"));
    }

    [Test]
    public async Task Run_PrintsLogFilePath() {
        var console = new TestConsole();
        var code = await CliApp.RunAsync(["run", Sample("simulator.json"), "--script", Sample("smoke.txt")], console).WaitAsync(Wait);

        Assert.That(code, Is.EqualTo(0), console.Output);
        Assert.That(console.Output.Replace("\n", ""), Does.Contain("log: ").And.Contain("dcc-"));
    }

    [Test]
    public async Task Script_Watch_IsSkipped() {
        await using var service = await StartSample();
        var console = new TestConsole();

        var code = await new ShellRunner(service, console).RunScriptAsync(new StringReader("watch\nstatus"), CancellationToken.None).WaitAsync(Wait);

        Assert.That(code, Is.EqualTo(0));
        Assert.That(console.Output, Does.Contain("watch: interactive only, skipped"));
    }

    // ---- rule engine commands ----------------------------------------------------------------

    private static async Task<RailwayService> StartRulesDemo(RailwayConfig? config = null) {
        var service = NewRulesService(config ?? ConfigLoader.Load(Sample("rules-demo.json")));
        await service.StartAsync().WaitAsync(Wait);
        await service.WhenSignalsIdleAsync().WaitAsync(Wait);
        return service;
    }

    private static RailwayService NewRulesService(RailwayConfig config) {
        var registry = new ConnectionPluginRegistry(Logger.None);
        registry.Register(typeof(SimulatorFactory));
        return new RailwayService(config, registry, Logger.None);
    }

    /// <summary>A book whose pattern has uncovered cases and an unreachable rule (line 12), with one mast on it.</summary>
    private static RailwayConfig GapsFixture() =>
        ConfigLoader.Load(Path.Combine(AppContext.BaseDirectory, "Fixtures", "cli-gaps.json"));

    private static async Task<string> Run(RailwayService service, params string[] lines) {
        var console = new TestConsole { Profile = { Width = 200 } };
        var code = await new ShellRunner(service, console).RunScriptAsync(new StringReader(string.Join('\n', lines)), CancellationToken.None).WaitAsync(Wait);
        Assert.That(code, Is.EqualTo(0), console.Output);
        return console.Output;
    }

    private static string Row(string output, string first) =>
        output.Split('\n').Single(l => l.Contains($" {first} ", StringComparison.Ordinal) && l.Contains('│'));

    [Test]
    public void Parse_Signals() => Assert.That(ShellCommandParser.Parse("signals"), Is.EqualTo(new SignalsCommand()));

    [Test]
    public void Parse_SignalRelease() =>
        Assert.That(ShellCommandParser.Parse("signal A-end release"), Is.EqualTo(new SignalReleaseCommand("A-end")));

    [Test]
    public void Parse_SignalRelease_IsNotAnAspectName() =>
        Assert.That(ShellCommandParser.Parse("signal A-end RELEASE"), Is.EqualTo(new SignalReleaseCommand("A-end")));

    [Test]
    public void Parse_SignalAspectStillWorks() =>
        Assert.That(ShellCommandParser.Parse("signal A-end Stop"), Is.EqualTo(new SignalCommand("A-end", "Stop")));

    [Test]
    public void Parse_SignalMultiWordAspect_TakesTheRestOfTheLine() =>
        Assert.That(ShellCommandParser.Parse("signal A-end Medium to Clear"), Is.EqualTo(new SignalCommand("A-end", "Medium to Clear")));

    [Test]
    public void Parse_SignalMultiWordAspect_CollapsesWhitespace() =>
        Assert.That(ShellCommandParser.Parse("  signal A-end   Medium \t to  Clear  "), Is.EqualTo(new SignalCommand("A-end", "Medium to Clear")));

    [Test]
    public void Parse_SignalReleaseThenMoreWords_IsAnAspect() =>
        Assert.That(ShellCommandParser.Parse("signal A-end release now"), Is.EqualTo(new SignalCommand("A-end", "release now")));

    [Test]
    public async Task Signal_MultiWordAspectOnUcorSample_HoldsAtThatAspect() {
        await using var service = await StartRulesDemo(ConfigLoader.Load(Sample("ucor-sample.json")));

        var output = await Run(service, "signal A-end Medium to Clear", "signals");

        Assert.That(Row(output, "A-end"), Does.Match(@"A-end\s+│\s+Medium to Clear\s+│\s+held\s+│\s+yes"), output);
    }

    [Test]
    public void Parse_Why() => Assert.That(ShellCommandParser.Parse("why A-end"), Is.EqualTo(new WhyCommand("A-end")));

    [Test]
    public void Parse_Why_NeedsAMast() =>
        Assert.That(Assert.Throws<FormatException>(() => ShellCommandParser.Parse("why"))!.Message, Does.Contain("usage: why <mast>"));

    [Test]
    public void Parse_RulesTable() =>
        Assert.That(ShellCommandParser.Parse("rules table demo block-signal"), Is.EqualTo(new RulesTableCommand("demo", "block-signal")));

    [TestCase("rules")]
    [TestCase("rules table demo")]
    [TestCase("rules list demo block-signal")]
    public void Parse_RulesTable_BadForms_ThrowUsage(string line) =>
        Assert.That(Assert.Throws<FormatException>(() => ShellCommandParser.Parse(line))!.Message, Does.Contain("usage: rules table <book> <pattern>"));

    [Test]
    public void Help_ListsRuleCommands() {
        var text = string.Join('\n', ShellCommandParser.Help.Select(h => h.Syntax));
        Assert.That(text, Does.Contain("signals").And.Contain("signal <mast> release").And.Contain("why <mast>").And.Contain("rules table <book> <pattern>"));
    }

    [Test]
    public void EventFormatter_SignalChanged_ShowsReasonOrHeld() {
        Assert.That(EventFormatter.Describe(new SignalChanged("A-end", "Approach") { Reason = "my-layout/turnout-signal line 15" }),
            Is.EqualTo("A-end → Approach (my-layout/turnout-signal line 15)"));
        Assert.That(EventFormatter.Describe(new SignalChanged("A-end", "Stop") { Held = true }), Is.EqualTo("A-end → Stop (held)"));
        Assert.That(EventFormatter.Describe(new SignalChanged("A-end", "Stop")), Is.EqualTo("A-end → Stop"));
    }

    [Test]
    public async Task Signals_ShowsHeldAndRules() {
        await using var service = await StartRulesDemo();

        var output = await Run(service, "signal B-end Stop", "signals");

        Assert.That(Row(output, "B-end"), Does.Match(@"B-end\s+│\s+Stop\s+│\s+held\s+│\s+yes"), output);
        Assert.That(Row(output, "A-end"), Does.Match(@"A-end\s+│\s+\S+.*│\s+rules\s+│\s+yes"), output);
        Assert.That(Row(output, "D-end"), Does.Match(@"held"), "a mast without rules is always held");
    }

    [Test]
    public async Task Release_ReturnsToRules() {
        await using var service = await StartRulesDemo();

        var output = await Run(service, "signal before-A Stop", "signal before-A release", "signals", "why before-A");

        Assert.That(output, Does.Contain("signal before-A released"));
        Assert.That(Row(output, "before-A"), Does.Contain("rules").And.Not.Contain("held"), output);
        Assert.That(output, Does.Contain("demo / block-signal / line "));
    }

    [Test]
    public async Task Why_ShowsLine() {
        await using var service = await StartRulesDemo();

        var output = await Run(service, "sim block B occupied");
        await service.WhenSignalsIdleAsync().WaitAsync(Wait);
        output = await Run(service, "why A-end");

        Assert.That(output, Does.Contain("demo / turnout-signal / line 20"), output);
        Assert.That(output, Does.Contain("B = occupied"));
        Assert.That(output, Does.Contain("t1 = normal"));
        Assert.That(output, Does.Contain("Stop"));
    }

    [Test]
    public async Task Why_OnHeldAndRuleless_PrintsHeldAt_WithoutSlots() {
        await using var service = await StartRulesDemo();

        var output = await Run(service, "signal A-end Approach", "why A-end", "signal D-end Clear", "why D-end");

        var lines = output.Split('\n').Select(l => l.Trim()).ToList();
        Assert.That(lines, Does.Contain("held at Approach").And.Contain("held at Clear"), output);
        Assert.That(output, Does.Not.Contain("next:").And.Not.Contain("B = "), "a held mast's slots are not printed");
    }

    [Test]
    public async Task Why_EvaluationFailed_PrintsCantEvaluate() {
        // The service refuses every config `config check` rejects, so no config it accepts fails to evaluate. The engine
        // reads a mast's rules at each evaluation, so rebinding A-end's signal slot to a block after the service has
        // checked the config (nothing does this outside a test) makes its evaluation fail at run time.
        var config = ConfigLoader.Load(Sample("rules-demo.json"));
        var rules = new Dictionary<string, string>(config.Signals.Single(m => m.Id == "A-end").Rules!);
        config = config with { Signals = config.Signals.Select(m => m.Id != "A-end" ? m : m with { Rules = rules }).ToArray() };
        var service = NewRulesService(config);
        await using var _ = service;
        rules["nextSignal"] = "B";
        await service.StartAsync().WaitAsync(Wait);
        await service.WhenSignalsIdleAsync().WaitAsync(Wait);

        var output = await Run(service, "why A-end");

        Assert.That(output, Does.Contain("can't evaluate: 'B' is not a signal → Stop"), output);
    }

    [Test]
    public async Task Why_NoRuleMatched_PrintsIt() {
        await using var service = await StartRulesDemo(GapsFixture());

        var output = await Run(service, "why G");

        Assert.That(output, Does.Contain("gaps / gappy / no rule matched → Stop"), output);
        Assert.That(output, Does.Contain("t: t1 = thrown"), output);
    }

    [Test]
    public async Task Why_BeforeTheRulesHaveRun_PrintsNoRule() {
        await using var service = NewRulesService(ConfigLoader.Load(Sample("rules-demo.json")));

        var output = await Run(service, "why A-end");

        Assert.That(output, Does.Contain("no rule → ?"), output);
    }

    [TestCase("why nowhere", "no signal called 'nowhere'")]
    [TestCase("signal nowhere release", "no signal called 'nowhere'")]
    [TestCase("rules table nope block-signal", "no rule book called 'nope'")]
    [TestCase("rules table demo nope", "has no pattern 'nope'")]
    public async Task UnknownEntities_PrintErrorNotStackTrace(string line, string expected) {
        await using var service = await StartRulesDemo();
        var console = new TestConsole { Profile = { Width = 200 } };

        var keepGoing = await new ShellRunner(service, console).ExecuteAsync(line, CancellationToken.None).WaitAsync(Wait);

        Assert.That(keepGoing, Is.True);
        Assert.That(console.Output, Does.Contain("error: ").And.Contain(expected));
        Assert.That(console.Output, Does.Not.Contain(" at "));
    }

    [Test]
    public async Task RulesTable_Prints() {
        await using var service = await StartRulesDemo();

        var output = await Run(service, "rules table demo turnout-signal");

        Assert.That(output, Does.Contain("Medium to Approach").And.Contain("Stop"));
        Assert.That(output, Does.Contain("diverging"));
        Assert.That(output, Does.Not.Contain("uncovered").And.Not.Contain("unreachable"));

        await using var gaps = NewRulesService(GapsFixture());
        output = await Run(gaps, "rules table gaps gappy");

        Assert.That(output, Does.Contain("uncovered (falls to Stop):"), output);
        Assert.That(output, Does.Contain("unreachable rules: line 12"), output);
    }

    [Test]
    public async Task Status_ShowsHeldSignalCount() {
        await using var service = await StartRulesDemo();

        var output = await Run(service, "signal A-end Stop", "status");

        // D-end and E-end have no rules: always held; A-end now too.
        Assert.That(output, Does.Contain("signals: 3 held"), output);
    }

    [Test]
    public async Task Feed_SignalChangedShowsReason() {
        await using var service = await StartRulesDemo();
        var console = new SharedConsole(); // the feed writes while the test reads
        var runner = new ShellRunner(service, console);
        using var stop = new CancellationTokenSource();

        var feed = runner.RunEventFeedAsync(stop.Token);
        await runner.ExecuteAsync("sim block A occupied", CancellationToken.None).WaitAsync(Wait);
        await WaitForOutput(console, "before-A → Stop (demo/block-signal line 13)");
        await runner.ExecuteAsync("signal before-A Approach", CancellationToken.None).WaitAsync(Wait);
        await WaitForOutput(console, "before-A → Approach (held)");
        await stop.CancelAsync();
        await feed.WaitAsync(Wait);
    }

    [Test]
    public async Task Feed_LineNeverSplitsACommandsOutput() {
        await using var service = await StartRulesDemo();
        Task? blockSet = null;
        // While `why` is part-way through its lines, a block changes; the feed must wait for the command to finish.
        var console = new SharedConsole(text => text.Contains("demo / block-signal", StringComparison.Ordinal),
            () => blockSet = service.SetSimBlockAsync("E", true, CancellationToken.None), "block E occupied");
        var runner = new ShellRunner(service, console);
        using var stop = new CancellationTokenSource();

        var feed = runner.RunEventFeedAsync(stop.Token);
        await runner.ExecuteAsync("why before-A", CancellationToken.None).WaitAsync(Wait);
        await WaitForOutput(console, "block E occupied");
        await blockSet!.WaitAsync(Wait);
        await stop.CancelAsync();
        await feed.WaitAsync(Wait);

        var output = console.Output;
        Assert.That(console.Overlaps, Is.Zero, "a write started while another was in progress:\n" + output);
        Assert.That(output.IndexOf("block E occupied", StringComparison.Ordinal),
            Is.GreaterThan(output.IndexOf("nextSignal: ", StringComparison.Ordinal)), "the feed line split why's output:\n" + output);
    }

    /// <summary>
    /// A <see cref="TestConsole"/> that is safe to read while other threads write (TestConsole's own buffer is not), and
    /// counts writes started while another was in progress. Optionally, on the first write whose text matches
    /// <paramref name="pauseAfter"/> it runs <paramref name="interrupt"/>, then waits (bounded) for a write containing
    /// <paramref name="interruption"/> before returning, giving another thread the chance to write mid-output.
    /// </summary>
    private sealed class SharedConsole(Func<string, bool>? pauseAfter = null, Action? interrupt = null, string? interruption = null) : IAnsiConsole {
        private static readonly TimeSpan Chance = TimeSpan.FromMilliseconds(500);
        private readonly TestConsole _inner = new() { Profile = { Width = 200 } };
        private readonly ManualResetEventSlim _interrupted = new();
        private int _inside;
        private int _paused;
        private int _overlaps;

        public string Output {
            get { lock (_inner) return _inner.Output; }
        }

        public int Overlaps => Volatile.Read(ref _overlaps);
        public Profile Profile => _inner.Profile;
        public IAnsiConsoleCursor Cursor => _inner.Cursor;
        public IAnsiConsoleInput Input => _inner.Input;
        public IExclusivityMode ExclusivityMode => _inner.ExclusivityMode;
        public RenderPipeline Pipeline => _inner.Pipeline;
        public void Clear(bool home) => Record(() => _inner.Clear(home));
        public void Write(IRenderable renderable) => Record(() => _inner.Write(renderable));
        public void WriteAnsi(Action<AnsiWriter> action) => Record(() => _inner.WriteAnsi(action));

        private void Record(Action write) {
            if (Interlocked.Increment(ref _inside) > 1) Interlocked.Increment(ref _overlaps);
            try {
                string text;
                lock (_inner) {
                    var before = _inner.Output.Length;
                    write();
                    text = _inner.Output[before..];
                }
                if (interruption != null && text.Contains(interruption, StringComparison.Ordinal)) _interrupted.Set();
                if (pauseAfter != null && pauseAfter(text) && Interlocked.Exchange(ref _paused, 1) == 0) {
                    interrupt?.Invoke();
                    _interrupted.Wait(Chance);
                }
            } finally {
                Interlocked.Decrement(ref _inside);
            }
        }
    }

    [Test]
    public async Task ConfigCheck_RulesDemoSample_ExitCode0() {
        var console = new TestConsole { Profile = { Width = 200 } };
        var code = await CliApp.RunAsync(["config", "check", Sample("rules-demo.json")], console).WaitAsync(Wait);

        Assert.That(code, Is.EqualTo(0), console.Output);
    }

    private static async Task WaitForOutput(SharedConsole console, string text) {
        var deadline = DateTime.UtcNow + Wait;
        while (!console.Output.Contains(text, StringComparison.Ordinal)) {
            if (DateTime.UtcNow > deadline) Assert.Fail($"Timed out waiting for '{text}' in:\n{console.Output}");
            await Task.Delay(5);
        }
    }

    [Test]
    public async Task Script_BadLine_StopsWithLineNumber() {
        await using var service = await StartSample();
        var console = new TestConsole();
        var runner = new ShellRunner(service, console);

        var code = await runner.RunScriptAsync(new StringReader("power on\nturnout nope thrown\nlight platform on"), CancellationToken.None)
                               .WaitAsync(Wait);

        Assert.That(code, Is.EqualTo(1));
        Assert.That(console.Output, Does.Contain("line 2: no turnout called 'nope'"));
        Assert.That(service.State.Light("sim", 201), Is.Null, "platform was never switched");
    }

    [Test]
    public async Task Execute_SpeedWithoutDirection_KeepsReverse() {
        await using var service = await StartSample();
        var runner = new ShellRunner(service, new TestConsole());

        await runner.ExecuteAsync("loco gp9 speed 40 rev", CancellationToken.None).WaitAsync(Wait);
        await runner.ExecuteAsync("loco gp9 speed 20", CancellationToken.None).WaitAsync(Wait);

        var state = service.State.Loco("sim", new DCCAddress(3204, DCCAddressType.Long));
        Assert.That((state!.Speed, state.Direction), Is.EqualTo((20, DCCDirection.Reverse)));
    }

    [Test]
    public void Parse_LocoSpeedWithoutDirection_HasNullDirection() =>
        Assert.That(ShellCommandParser.Parse("loco gp9 speed 20"), Is.EqualTo(new LocoSpeedCommand("gp9", 20, null)));

    [Test]
    public async Task Script_LineNumbers_CountBlankAndCommentLines() {
        await using var service = await StartSample();
        var console = new TestConsole();

        var code = await new ShellRunner(service, console)
                         .RunScriptAsync(new StringReader("# c\n\npower on\nturnout nope thrown"), CancellationToken.None).WaitAsync(Wait);

        Assert.That(code, Is.EqualTo(1));
        Assert.That(console.Output, Does.Contain("line 4: no turnout called 'nope'"));
    }

    [Test]
    public async Task SmokeScript_Passes() {
        await using var service = await StartSample();
        var console = new TestConsole();
        var runner = new ShellRunner(service, console);

        using var script = File.OpenText(Sample("smoke.txt"));
        var code = await runner.RunScriptAsync(script, CancellationToken.None).WaitAsync(Wait);

        Assert.That(code, Is.EqualTo(0), console.Output);
        Assert.That(console.Output, Does.Not.Contain("error"));
        Assert.That(service.State.Turnout("sim", 12), Is.EqualTo(DCCTurnoutState.Thrown));
        Assert.That(service.State.Block("block-1"), Is.True);
        Assert.That(service.State.Mast("s3"), Is.EqualTo("Approach"));
    }

    // ---- dcc commands ------------------------------------------------------------------------

    [Test]
    public async Task ConfigCheck_InvalidConfig_ExitCode1() {
        var path = Path.Combine(Path.GetTempPath(), $"dcc-bad-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(path, """
            { "connections": [ { "name": "x", "plugin": "NoSuchPlugin" } ],
              "turnouts": [ { "id": "t1", "connection": "nowhere", "address": 1 } ] }
            """);
        try {
            var console = new TestConsole();
            var code = await CliApp.RunAsync(["config", "check", path], console).WaitAsync(Wait);

            Assert.That(code, Is.EqualTo(1), console.Output);
            Assert.That(console.Output, Does.Contain("unknown plugin 'NoSuchPlugin'"));
            Assert.That(console.Output, Does.Contain("unknown connection 'nowhere'"));
        } finally {
            File.Delete(path);
        }
    }

    [Test]
    public async Task ConfigCheck_OnlyWarnings_ExitCode0() {
        var path = Path.Combine(Path.GetTempPath(), $"dcc-warn-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(path, """
            { "connections": [ { "name": "cab", "plugin": "NCEPowerCab",
                "adapter": { "type": "NCEUSBSerial", "port": "/dev/null" },
                "pollers": [ { "type": "AIU", "cab": 4 } ] } ] }
            """);
        try {
            var console = new TestConsole();
            var code = await CliApp.RunAsync(["config", "check", path], console).WaitAsync(Wait);

            Assert.That(code, Is.EqualTo(0), console.Output);
            Assert.That(console.Output, Does.Contain("warning: connection 'cab': AIU over USB"));
        } finally {
            File.Delete(path);
        }
    }

    [Test]
    public async Task ConfigCheck_RuleBookProblems_PrintFileLineColumn() {
        var dir = Path.Combine(Path.GetTempPath(), $"dcc-rules-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var config = Path.Combine(dir, "layout.json");
        var book = Path.Combine(dir, "my.rules");
        await File.WriteAllTextAsync(config, """
            { "connections": [ { "name": "sim", "plugin": "Simulator" } ], "ruleBooks": [ "my.rules" ] }
            """);
        await File.WriteAllTextAsync(book, "book \"Mine\"\nstop \"Stop\"\naspects\n  Stop = top red\n" +
                                           "pattern p(b, spare)\n  when b is occupied -> Nope\n  otherwise -> Stop\n");
        try {
            var console = new TestConsole { Profile = { Width = 300 } };
            var code = await CliApp.RunAsync(["config", "check", config], console).WaitAsync(Wait);

            Assert.That(code, Is.EqualTo(1), console.Output);
            Assert.That(console.Output, Does.Contain("my.rules:6:3: error: aspect 'Nope' is not in book 'Mine'"));
            Assert.That(console.Output, Does.Contain("my.rules:5:1: warning: slot 'spare' of pattern 'p' is never used"));
            Assert.That(console.Output, Does.Not.Contain("warning: my.rules"));
        } finally {
            File.Delete(config);
            File.Delete(book);
            Directory.Delete(dir);
        }
    }

    [Test]
    public async Task ConfigCheck_PluginError_ExitCode1() {
        var path = Path.Combine(Path.GetTempPath(), $"dcc-plugin-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(path, """
            { "connections": [ { "name": "cab", "plugin": "NCEPowerCab", "adapter": { "type": "NCEUSBSerial" } } ] }
            """);
        try {
            var console = new TestConsole();
            var code = await CliApp.RunAsync(["config", "check", path], console).WaitAsync(Wait);

            Assert.That(code, Is.EqualTo(1), console.Output);
            Assert.That(console.Output, Does.Contain("needs a port"));
        } finally {
            File.Delete(path);
        }
    }

    [Test]
    public async Task Status_ShowsConnectionReason() {
        await using var service = await StartSample();
        service.Connections["sim"].GetService<DCCRailway.Controller.Connections.Services.ISimulatorControl>().InjectFault("cable pulled");
        var console = new TestConsole { Profile = { Width = 200 } };

        await new ShellRunner(service, console).ExecuteAsync("status", CancellationToken.None).WaitAsync(Wait);

        Assert.That(console.Output, Does.Contain("cable pulled"));
    }

    [Test]
    public async Task Status_ShowsCommandedAndKnownPosition() {
        var registry = new ConnectionPluginRegistry(Logger.None);
        registry.Register(typeof(SimulatorFactory));
        var config = new RailwayConfig {
            Connections = [new DCCRailway.Controller.Connections.Config.ConnectionConfig { Name = "sim", Plugin = "Simulator" }],
            // plain: known at once; feedback 1:1 (sensor 0, inactive = normal) never reports thrown: commanded, position unknown
            Turnouts = [new TurnoutConfig("plain", "sim", 1, "thrown"), new TurnoutConfig("fb", "sim", 2, "thrown", Feedback: "1:1")]
        };
        await using var service = new RailwayService(config, registry, Logger.None, new Fakes.CountingTimeProvider());
        await service.StartAsync().WaitAsync(Wait);
        var console = new TestConsole { Profile = { Width = 200 } };

        await new ShellRunner(service, console).ExecuteAsync("status", CancellationToken.None).WaitAsync(Wait);

        var lines = console.Output.Split('\n');
        Assert.That(lines.Any(l => l.Contains("commanded") && l.Contains("position")), console.Output);
        Assert.That(lines.Single(l => l.Contains(" plain ")), Does.Match(@"plain\s.*thrown\s.*thrown"), console.Output);
        Assert.That(lines.Single(l => l.Contains(" fb ")), Does.Match(@"fb\s.*thrown\s.*\?"), console.Output);
    }

    [Test]
    public async Task ConfigCheck_Sample_ExitCode0() {
        var console = new TestConsole();
        var code = await CliApp.RunAsync(["config", "check", Sample("simulator.json")], console).WaitAsync(Wait);

        Assert.That(code, Is.EqualTo(0), console.Output);
        Assert.That(console.Output, Does.Contain("yard-1"));
    }

    [Test]
    public async Task Run_WithScript_RunsSmokeAgainstSimulator() {
        var console = new TestConsole();
        var code = await CliApp.RunAsync(["run", Sample("simulator.json"), "--script", Sample("smoke.txt")], console).WaitAsync(Wait);

        Assert.That(code, Is.EqualTo(0), console.Output);
    }
}
