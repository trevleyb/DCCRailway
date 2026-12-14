using AngleSharp.Dom;
using Bunit;
using DCCRailway.Client;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Web.Components;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>The chips for lights, routes, blocks, signals and connections, the moving loco's row, and the turnout chip's name.</summary>
[TestFixture]
public class ChipTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession _session = null!;

    [SetUp]
    public async Task SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose; // Radzen's notifications reach for JS
        _ctx.Services.AddRadzenComponents();
        _control = new FakeControl(Railway());
        _session = await Sessions.ReadyAsync(_ctx, _control);
    }

    [TearDown]
    public async Task TearDown() {
        await _session.DisposeAsync();
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    // ---- turnout: the name

    [Test]
    public void Turnout_shows_its_name_after_its_id() {
        var cut = Render<TurnoutChip>(p => p.Add(c => c.TurnoutId, "t1"));

        Assert.Multiple(() => {
            Assert.That(Button(cut).TextContent, Does.Contain("t1 Up main").And.Contain("closed"));
            Assert.That(Button(cut).GetAttribute("aria-label"), Is.EqualTo("Turnout t1 Up main, closed"));
            Assert.That(Button(cut).GetAttribute("title"), Is.EqualTo("t1 Up main: closed"));
        });
    }

    // ---- light

    [TestCase(true, "on", "dcc-chip--on", "true")]
    [TestCase(false, "off", null, "false")]
    [TestCase(null, "not known", "dcc-chip--unknown", null)]
    public void Light_shows_its_state(bool? on, string word, string? modifier, string? pressed) {
        SetLight("lt1", on);
        var cut = RenderLight();

        Assert.Multiple(() => {
            Assert.That(Button(cut).TextContent, Does.Contain("lt1 Platform lamps").And.Contain(word));
            Assert.That(Button(cut).GetAttribute("aria-label"), Is.EqualTo($"Light lt1 Platform lamps, {word}"));
            Assert.That(Button(cut).GetAttribute("title"), Is.EqualTo($"lt1 Platform lamps: {word}"));
            Assert.That(Button(cut).GetAttribute("aria-pressed"), Is.EqualTo(pressed));
            if (modifier is null) Assert.That(Button(cut).ClassList, Is.EquivalentTo(new[] { "dcc-chip" }));
            else Assert.That(Button(cut).ClassList, Does.Contain(modifier));
        });
    }

    [Test]
    public void Light_without_a_name_shows_its_id() {
        var cut = Render<LightChip>(p => p.Add(c => c.LightId, "lt2").Add(c => c.NoEventTimeout, TimeSpan.FromMinutes(1)));

        Assert.That(Button(cut).GetAttribute("aria-label"), Is.EqualTo("Light lt2, off"));
    }

    [Test]
    public async Task Light_rerenders_for_its_own_event_and_not_for_another() {
        await AssertWakesOnlyForItsOwn(RenderLight(), new StateKey(StateKind.Light, "lt2"), new LightChanged("sim", 11, true),
            new StateKey(StateKind.Light, "lt1"), new LightChanged("sim", 10, true));
    }

    [Test]
    public async Task Light_shows_not_known_while_the_link_is_lost_and_ignores_taps() {
        var cut = RenderLight();

        await LoseTheLink();

        cut.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(Button(cut).TextContent, Does.Contain("not known"));
            Assert.That(Button(cut).GetAttribute("aria-disabled"), Is.EqualTo("true"));
        }), Wait);
        Button(cut).Click();
        Assert.That(_control.Calls, Is.Empty);
    }

    [Test]
    public void Light_tap_switches_it_and_shows_changing() {
        var cut = RenderLight();

        Button(cut).Click();

        Assert.That(_control.Calls.Select(c => (c.Method, c.Args)), Is.EqualTo(new[] { ("SetLightAsync", new object?[] { "lt1", true }) }));
        Assert.Multiple(() => {
            Assert.That(Button(cut).TextContent, Does.Contain("changing"));
            Assert.That(Button(cut).ClassList, Does.Contain("dcc-chip--changing"));
            Assert.That(Button(cut).GetAttribute("aria-busy"), Is.EqualTo("true"));
            Assert.That(Button(cut).GetAttribute("aria-disabled"), Is.EqualTo("true"));
            Assert.That(Button(cut).HasAttribute("aria-pressed"), Is.False);
        });
    }

    [Test]
    public void Light_tap_on_on_switches_it_off() {
        SetLight("lt1", true);
        var cut = RenderLight();

        Button(cut).Click();

        Assert.That(_control.Calls.Single().Args, Is.EqualTo(new object?[] { "lt1", false }));
    }

    [Test]
    public void Light_tap_on_not_known_switches_it_off() {
        SetLight("lt1", null);
        var cut = RenderLight();

        Button(cut).Click();

        Assert.That(_control.Calls.Single().Args, Is.EqualTo(new object?[] { "lt1", false }));
    }

    [Test]
    public async Task Light_changing_ends_when_its_event_shows_the_new_state() {
        var cut = RenderLight();
        Button(cut).Click();
        Assert.That(Button(cut).TextContent, Does.Contain("changing"));

        SetLight("lt1", true);
        await _control.RaiseAsync(new LightChanged("sim", 10, true));

        cut.WaitForState(() => Button(cut).TextContent.Contains("on") && !Button(cut).TextContent.Contains("changing"), Wait);
        Assert.That(Button(cut).HasAttribute("aria-busy"), Is.False);
    }

    [Test]
    public async Task Light_changing_does_not_end_for_an_event_that_leaves_it_as_it_was() {
        var cut = RenderLight();
        Button(cut).Click();
        var delivered = DeliveredAfterTheChip(new StateKey(StateKind.Light, "lt1"));

        await _control.RaiseAsync(new LightChanged("sim", 10, false));
        Assert.That(() => delivered(), Is.EqualTo(1).After(5000, 10));
        Button(cut).Click();

        Assert.Multiple(() => {
            Assert.That(Button(cut).TextContent, Does.Contain("changing"));
            Assert.That(_control.Calls, Has.Count.EqualTo(1), "a tap while changing sends nothing");
        });
    }

    [Test]
    public async Task Light_changing_does_not_end_for_another_lights_event() {
        var cut = RenderLight();
        Button(cut).Click();
        var delivered = DeliveredAfterTheChip(new StateKey(StateKind.Light, "lt2"));

        SetLight("lt2", true);
        await _control.RaiseAsync(new LightChanged("sim", 11, true));

        Assert.That(() => delivered(), Is.EqualTo(1).After(5000, 10));
        Assert.That(Button(cut).TextContent, Does.Contain("changing"));
    }

    [Test]
    public void Light_changing_ends_at_the_timeout() {
        var cut = RenderLight(TimeSpan.FromMilliseconds(50));

        Button(cut).Click();

        cut.WaitForState(() => !Button(cut).TextContent.Contains("changing"), Wait);
        Assert.That(Button(cut).TextContent, Does.Contain("off"));
        Assert.That(Notifications(), Is.Empty, "not an error");
    }

    [Test]
    public void Light_timeout_is_twelve_seconds_unless_given() {
        Assert.That(new LightChip().NoEventTimeout, Is.EqualTo(TimeSpan.FromSeconds(12)));
    }

    [Test]
    public async Task Light_changing_ends_when_the_link_is_lost_while_the_call_is_out() {
        var hang = new TaskCompletionSource();
        _control.OnCall = _ => hang.Task;
        var cut = RenderLight();
        Button(cut).Click();

        await LoseTheLink();

        cut.WaitForState(() => Button(cut).TextContent.Contains("not known"), Wait);
        Assert.That(Button(cut).HasAttribute("aria-busy"), Is.False);
        await cut.InvokeAsync(hang.SetResult);
    }

    [Test]
    public async Task Light_removed_while_changing_shows_nothing() {
        var cut = RenderLight();
        Button(cut).Click();

        _control.State = _control.State with { Lights = [] };
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { "lights" }, []));

        cut.WaitForState(() => cut.FindAll("button").Count == 0, Wait);
    }

    [Test]
    public void Light_failed_call_ends_changing_and_reports_it() {
        _control.OnCall = _ => throw new InvalidOperationException("no answer");
        var cut = RenderLight();

        Button(cut).Click();

        cut.WaitForState(() => !Button(cut).TextContent.Contains("changing"), Wait);
        var message = Notifications().Single();
        Assert.Multiple(() => {
            Assert.That(Button(cut).TextContent, Does.Contain("off"));
            Assert.That(message.Severity, Is.EqualTo(NotificationSeverity.Error));
            Assert.That(message.Summary, Is.EqualTo("Light lt1"));
            Assert.That(message.Detail, Is.EqualTo("no answer"));
        });
    }

    [Test]
    public void Light_cancelled_call_is_not_reported() {
        _control.OnCall = _ => throw new TaskCanceledException();
        var cut = RenderLight();

        Button(cut).Click();

        cut.WaitForState(() => !Button(cut).TextContent.Contains("changing"), Wait);
        Assert.That(Notifications(), Is.Empty);
    }

    // ---- route

    [TestCase(RouteState.Inactive, "not set", null)]
    [TestCase(RouteState.Setting, "setting", "dcc-chip--setting")]
    [TestCase(RouteState.Active, "set", "dcc-chip--set")]
    public void Route_shows_its_state(RouteState state, string word, string? modifier) {
        SetRoute("r1", state);
        var cut = RenderRoute();

        Assert.Multiple(() => {
            Assert.That(Button(cut).QuerySelector(".dcc-chip-state")!.TextContent, Is.EqualTo(word));
            Assert.That(Button(cut).TextContent, Does.Contain("r1 Yard throat"));
            Assert.That(Button(cut).GetAttribute("aria-label"), Is.EqualTo($"Route r1 Yard throat, {word}"));
            Assert.That(Button(cut).GetAttribute("title"), Is.EqualTo($"r1 Yard throat: {word}"));
            if (modifier is null) Assert.That(Button(cut).ClassList, Is.EquivalentTo(new[] { "dcc-chip" }));
            else Assert.That(Button(cut).ClassList, Does.Contain(modifier));
        });
    }

    [Test]
    public async Task Route_rerenders_for_its_own_event_and_not_for_another() {
        await AssertWakesOnlyForItsOwn(RenderRoute(), new StateKey(StateKind.Route, "r2"), new RouteStateChanged("r2", RouteState.Active),
            new StateKey(StateKind.Route, "r1"), new RouteStateChanged("r1", RouteState.Active));
    }

    [Test]
    public async Task Route_shows_not_known_while_the_link_is_lost_never_not_set() {
        var cut = RenderRoute();

        await LoseTheLink();

        cut.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(Button(cut).QuerySelector(".dcc-chip-state")!.TextContent, Is.EqualTo("not known"));
            Assert.That(Button(cut).ClassList, Does.Contain("dcc-chip--unknown"));
            Assert.That(Button(cut).GetAttribute("aria-disabled"), Is.EqualTo("true"));
        }), Wait);
        Button(cut).Click();
        Assert.That(_control.Calls, Is.Empty);
    }

    [Test]
    public void Route_tap_sets_it_once_and_a_second_tap_while_the_call_is_out_sends_nothing() {
        var hang = new TaskCompletionSource();
        _control.OnCall = _ => hang.Task;
        var cut = RenderRoute();

        Button(cut).Click();
        Button(cut).Click();

        Assert.Multiple(() => {
            Assert.That(_control.Calls.Select(c => (c.Method, c.Args)), Is.EqualTo(new[] { ("SetRouteAsync", new object?[] { "r1" }) }));
            Assert.That(Button(cut).GetAttribute("aria-busy"), Is.EqualTo("true"));
            Assert.That(Button(cut).GetAttribute("aria-disabled"), Is.EqualTo("true"));
            Assert.That(Button(cut).QuerySelector(".dcc-chip-state")!.TextContent, Is.EqualTo("not set"), "the words come only from the route");
        });
        hang.SetResult();
        cut.WaitForState(() => !Button(cut).HasAttribute("aria-busy"), Wait);
        Button(cut).Click();
        Assert.That(_control.Calls, Has.Count.EqualTo(2), "once the call is back, a tap sends again");
    }

    [Test]
    public void Route_failed_call_is_reported() {
        _control.OnCall = _ => throw new InvalidOperationException("turnout t9 is not answering");
        var cut = RenderRoute();

        Button(cut).Click();

        cut.WaitForState(() => !Button(cut).HasAttribute("aria-busy"), Wait);
        var message = Notifications().Single();
        Assert.Multiple(() => {
            Assert.That(message.Severity, Is.EqualTo(NotificationSeverity.Error));
            Assert.That(message.Summary, Is.EqualTo("Route r1"));
            Assert.That(message.Detail, Is.EqualTo("turnout t9 is not answering"));
        });
    }

    // ---- block

    [TestCase(true, "occupied", "dcc-chip--occupied")]
    [TestCase(false, "clear", null)]
    [TestCase(null, "not known", "dcc-chip--unknown")]
    public void Block_shows_its_state(bool? occupied, string word, string? modifier) {
        SetBlock("b1", occupied);
        var cut = RenderBlock();

        Assert.Multiple(() => {
            Assert.That(cut.FindAll("button"), Is.Empty, "not a button");
            Assert.That(Chip(cut).TextContent, Does.Contain("b1 Up loop").And.Contain(word));
            Assert.That(Chip(cut).GetAttribute("aria-label"), Is.EqualTo($"Block b1 Up loop, {word}"));
            Assert.That(Chip(cut).GetAttribute("title"), Is.EqualTo($"b1 Up loop: {word}. Detected by s1, s2"));
            if (modifier is null) Assert.That(Chip(cut).ClassList, Is.EquivalentTo(new[] { "dcc-chip", "dcc-chip--static" }));
            else Assert.That(Chip(cut).ClassList, Does.Contain(modifier));
        });
    }

    [Test]
    public async Task Block_rerenders_for_its_own_event_and_not_for_another() {
        await AssertWakesOnlyForItsOwn(RenderBlock(), new StateKey(StateKind.Block, "b2"), new BlockChanged("b2", true),
            new StateKey(StateKind.Block, "b1"), new BlockChanged("b1", true));
    }

    [Test]
    public async Task Block_shows_not_known_while_the_link_is_lost() {
        SetBlock("b1", true);
        var cut = RenderBlock();

        await LoseTheLink();

        cut.WaitForAssertion(() => Assert.That(Chip(cut).GetAttribute("aria-label"), Is.EqualTo("Block b1 Up loop, not known")), Wait);
    }

    // ---- signal

    [Test]
    public void Signal_shows_its_aspect_as_given() {
        var cut = RenderSignal();

        Assert.Multiple(() => {
            Assert.That(cut.FindAll("button"), Is.Empty, "not a button");
            Assert.That(Chip(cut).TextContent, Does.Contain("M2 Up home").And.Contain("stop"));
            Assert.That(Chip(cut).GetAttribute("aria-label"), Is.EqualTo("Signal M2 Up home, stop"));
            Assert.That(Chip(cut).GetAttribute("title"), Is.EqualTo("M2 Up home: stop"));
            Assert.That(cut.FindAll(".dcc-chip-badge"), Is.Empty);
        });
    }

    [Test]
    public void Signal_with_no_aspect_shows_not_known() {
        SetSignal("M2", s => s with { Aspect = null });
        var cut = RenderSignal();

        Assert.Multiple(() => {
            Assert.That(Chip(cut).GetAttribute("aria-label"), Is.EqualTo("Signal M2 Up home, not known"));
            Assert.That(Chip(cut).ClassList, Does.Contain("dcc-chip--unknown"));
        });
    }

    [Test]
    public void Signal_held_and_out_of_step_are_said_and_shown_as_badges() {
        SetSignal("M2", s => s with { Held = true, InStep = false });
        var cut = RenderSignal();

        Assert.Multiple(() => {
            Assert.That(Chip(cut).GetAttribute("aria-label"), Is.EqualTo("Signal M2 Up home, stop, held, out of step"));
            Assert.That(cut.FindAll(".dcc-chip-badge").Select(b => b.TextContent), Is.EqualTo(new[] { "held", "out of step" }));
            Assert.That(Chip(cut).GetAttribute("title"), Is.EqualTo("M2 Up home: stop, held, out of step"));
        });
    }

    [Test]
    public async Task Signal_rerenders_for_its_own_event_and_not_for_another() {
        await AssertWakesOnlyForItsOwn(RenderSignal(), new StateKey(StateKind.Signal, "M3"), new SignalChanged("M3", "clear"),
            new StateKey(StateKind.Signal, "M2"), new SignalChanged("M2", "clear"));
    }

    [Test]
    public async Task Signal_shows_only_not_known_while_the_link_is_lost() {
        SetSignal("M2", s => s with { Held = true, InStep = false });
        var cut = RenderSignal();

        await LoseTheLink();

        cut.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(Chip(cut).GetAttribute("aria-label"), Is.EqualTo("Signal M2 Up home, not known"));
            Assert.That(cut.FindAll(".dcc-chip-badge"), Is.Empty);
        }), Wait);
    }

    // ---- connection

    [TestCase(ConnectionState.Connected, "connected", null)]
    [TestCase(ConnectionState.Connecting, "connecting", "dcc-chip--connecting")]
    [TestCase(ConnectionState.Disconnected, "disconnected", "dcc-chip--disconnected")]
    [TestCase(ConnectionState.Faulted, "faulted", "dcc-chip--faulted")]
    public void Connection_shows_its_state(ConnectionState state, string word, string? modifier) {
        SetConnection("sim", c => c with { State = state });
        var cut = RenderConnection();

        Assert.Multiple(() => {
            Assert.That(cut.FindAll("button"), Is.Empty, "not a button");
            Assert.That(Chip(cut).TextContent, Does.Contain("sim").And.Contain(word));
            Assert.That(Chip(cut).GetAttribute("aria-label"), Is.EqualTo($"Connection sim, {word}, power not known"));
            if (modifier is null) Assert.That(Chip(cut).ClassList, Is.EquivalentTo(new[] { "dcc-chip", "dcc-chip--static" }));
            else Assert.That(Chip(cut).ClassList, Does.Contain(modifier));
        });
    }

    [TestCase(true, "power on")]
    [TestCase(false, "power off")]
    [TestCase(null, "power not known")]
    public void Connection_shows_its_power(bool? power, string words) {
        SetConnection("sim", c => c with { Power = power });
        var cut = RenderConnection();

        Assert.Multiple(() => {
            Assert.That(Chip(cut).TextContent, Does.Contain(words));
            Assert.That(Chip(cut).GetAttribute("aria-label"), Is.EqualTo($"Connection sim, connected, {words}"));
            Assert.That(Chip(cut).GetAttribute("title"), Is.EqualTo($"sim: connected, {words}"));
        });
    }

    [Test]
    public async Task Connection_rerenders_for_its_own_event_and_not_for_another() {
        await AssertWakesOnlyForItsOwn(RenderConnection(), new StateKey(StateKind.Connection, "cab2"), new PowerChanged("cab2", true),
            new StateKey(StateKind.Connection, "sim"), new PowerChanged("sim", true));
    }

    [Test]
    public async Task Connection_shows_not_known_for_state_and_power_while_the_link_is_lost() {
        SetConnection("sim", c => c with { Power = true });
        var cut = RenderConnection();

        await LoseTheLink();

        cut.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(Chip(cut).GetAttribute("aria-label"), Is.EqualTo("Connection sim, not known, power not known"));
            Assert.That(Chip(cut).ClassList, Does.Contain("dcc-chip--unknown"));
        }), Wait);
    }

    // ---- moving loco

    [TestCase(null)]
    [TestCase(0)]
    public void Moving_loco_is_hidden_when_not_moving(int? speed) {
        SetLoco("L1", speed, DCCDirection.Forward);
        var cut = RenderLoco();

        Assert.That(cut.Markup.Trim(), Is.Empty);
    }

    [TestCase(DCCDirection.Forward, "forward")]
    [TestCase(DCCDirection.Reverse, "reverse")]
    public void Moving_loco_shows_its_name_speed_and_direction(DCCDirection direction, string word) {
        SetLoco("L1", 42, direction);
        var cut = RenderLoco();

        var row = cut.Find(".dcc-loco-row");
        Assert.Multiple(() => {
            Assert.That(row.TextContent, Does.Contain("L1").And.Contain("Big Boy").And.Contain("42").And.Contain(word));
            Assert.That(row.GetAttribute("aria-label"), Is.EqualTo($"Loco L1 Big Boy, speed 42, {word}"));
            Assert.That(StopButton(cut).TextContent.Trim(), Is.EqualTo("Stop"));
        });
    }

    [Test]
    public void Moving_loco_stop_calls_stop() {
        SetLoco("L1", 42, DCCDirection.Forward);
        var cut = RenderLoco();

        StopButton(cut).Click();

        Assert.That(_control.Calls.Select(c => (c.Method, c.Args)), Is.EqualTo(new[] { ("StopLocoAsync", new object?[] { "L1" }) }));
    }

    [Test]
    public void Moving_loco_stop_is_busy_while_the_call_is_out() {
        var hang = new TaskCompletionSource();
        _control.OnCall = _ => hang.Task;
        SetLoco("L1", 42, DCCDirection.Forward);
        var cut = RenderLoco();

        StopButton(cut).Click();
        StopButton(cut).Click();

        Assert.Multiple(() => {
            Assert.That(StopButton(cut).GetAttribute("aria-busy"), Is.EqualTo("true"));
            Assert.That(_control.Calls, Has.Count.EqualTo(1), "a tap while the call is out sends nothing");
        });
        hang.SetResult();
        cut.WaitForState(() => !StopButton(cut).HasAttribute("aria-busy"), Wait);
    }

    [Test]
    public void Moving_loco_failed_stop_is_reported() {
        _control.OnCall = _ => throw new InvalidOperationException("the command station did not answer");
        SetLoco("L1", 42, DCCDirection.Forward);
        var cut = RenderLoco();

        StopButton(cut).Click();

        cut.WaitForState(() => Notifications().Count == 1, Wait);
        var message = Notifications().Single();
        Assert.Multiple(() => {
            Assert.That(message.Severity, Is.EqualTo(NotificationSeverity.Error));
            Assert.That(message.Summary, Is.EqualTo("Loco L1"));
            Assert.That(message.Detail, Is.EqualTo("the command station did not answer"));
            Assert.That(StopButton(cut).HasAttribute("aria-busy"), Is.False);
        });
    }

    [Test]
    public async Task Moving_loco_rerenders_for_its_own_event_and_not_for_another() {
        SetLoco("L1", 42, DCCDirection.Forward);
        await AssertWakesOnlyForItsOwn(RenderLoco(),
            new StateKey(StateKind.Loco, "L2"), LocoEvent(4, 10),
            new StateKey(StateKind.Loco, "L1"), LocoEvent(3, 20));
    }

    [Test]
    public async Task Moving_loco_disappears_when_it_stops() {
        SetLoco("L1", 42, DCCDirection.Forward);
        var cut = RenderLoco();

        SetLoco("L1", 0, DCCDirection.Forward);
        await _control.RaiseAsync(LocoEvent(3, 0));

        cut.WaitForState(() => cut.Markup.Trim().Length == 0, Wait);
    }

    [Test]
    public async Task Moving_loco_shows_not_known_while_the_link_is_lost() {
        SetLoco("L1", 42, DCCDirection.Forward);
        var cut = RenderLoco();

        await LoseTheLink();

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-loco-row").GetAttribute("aria-label"), Is.EqualTo("Loco L1 Big Boy, speed not known")), Wait);
    }

    // ---- the railway

    private static RailwaySnapshot Railway() {
        var connections = new[] { new ConnectionConfig { Id = "sim", Plugin = "Simulator" }, new ConnectionConfig { Id = "cab2", Plugin = "Simulator" } };
        LocoConfig[] locos = [new LocoConfig("L1", 3, "sim") { Name = "Big Boy" }, new LocoConfig("L2", 4, "sim")];
        TurnoutConfig[] turnouts = [new TurnoutConfig("t1", "sim", 1) { Name = "Up main" }];
        LightConfig[] lights = [new LightConfig("lt1", "sim", 10) { Name = "Platform lamps" }, new LightConfig("lt2", "sim", 11)];
        SensorConfig[] sensors = [new SensorConfig("s1", "sim", 1, null), new SensorConfig("s2", "sim", 2, null)];
        BlockConfig[] blocks = [new BlockConfig("b1", ["s1", "s2"]) { Name = "Up loop" }, new BlockConfig("b2", [])];
        MastConfig[] signals = [new MastConfig("M2", "uk", []) { Name = "Up home" }, new MastConfig("M3", "uk", [])];
        RouteConfig[] routes = [new RouteConfig("r1", []) { Name = "Yard throat" }, new RouteConfig("r2", [])];
        var config = new ConfigSnapshot("test", null, RailwayConfig.DefaultRouteStepMs, connections, locos, turnouts, lights, sensors, blocks, [],
            signals, routes);
        return new RailwaySnapshot(config,
            connections.Select(c => new ConnectionSnapshot(c.Id, c.Plugin, ConnectionState.Connected, null, null)).ToList(),
            locos.Select(l => new LocoSnapshot(l.Id, l.Connection, l.Address, null, null, null)).ToList(),
            [new TurnoutSnapshot("t1", "sim", 1, null, DCCTurnoutState.Closed)],
            [new LightSnapshot("lt1", "sim", 10, false), new LightSnapshot("lt2", "sim", 11, false)],
            [new SensorSnapshot("s1", "sim", "1", "occupancy", false, false), new SensorSnapshot("s2", "sim", "2", "occupancy", false, false)],
            [new BlockSnapshot("b1", ["s1", "s2"], false), new BlockSnapshot("b2", [], false)],
            [new SignalSnapshot("M2", "uk", "stop", false, true), new SignalSnapshot("M3", "uk", "stop", false, true)],
            [new RouteSnapshot("r1", "Yard throat", RouteState.Inactive), new RouteSnapshot("r2", null, RouteState.Inactive)],
            1);
    }

    private void SetLight(string id, bool? on) =>
        _control.State = _control.State with { Lights = _control.State.Lights.Select(x => x.Id == id ? x with { On = on } : x).ToList() };

    private void SetRoute(string id, RouteState state) =>
        _control.State = _control.State with { Routes = _control.State.Routes.Select(x => x.Id == id ? x with { State = state } : x).ToList() };

    private void SetBlock(string id, bool? occupied) =>
        _control.State = _control.State with { Blocks = _control.State.Blocks.Select(x => x.Id == id ? x with { Occupied = occupied } : x).ToList() };

    private void SetSignal(string id, Func<SignalSnapshot, SignalSnapshot> change) =>
        _control.State = _control.State with { Signals = _control.State.Signals.Select(x => x.Id == id ? change(x) : x).ToList() };

    private void SetConnection(string id, Func<ConnectionSnapshot, ConnectionSnapshot> change) =>
        _control.State = _control.State with { Connections = _control.State.Connections.Select(x => x.Id == id ? change(x) : x).ToList() };

    private void SetLoco(string id, int? speed, DCCDirection? direction) =>
        _control.State = _control.State with {
            Locos = _control.State.Locos.Select(x => x.Id == id ? x with { Speed = speed, Direction = direction } : x).ToList()
        };

    private static LocoStateChanged LocoEvent(int address, int speed) =>
        new("sim", new DCCAddress(address, DCCAddressType.Short), speed, DCCDirection.Forward, new Dictionary<int, bool>(), LocoStateSource.Commanded);

    private Task LoseTheLink() =>
        _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable"));

    // ---- rendering

    private IRenderedComponent<T> Render<T>(Action<ComponentParameterCollectionBuilder<T>> parameters) where T : IComponent =>
        _ctx.Render<T>(p => {
            parameters(p);
            p.AddCascadingValue(_session.State!);
        });

    /// <summary>The light chip, waiting <paramref name="timeout"/> (a minute unless given: longer than any test) for word after a call.</summary>
    private IRenderedComponent<LightChip> RenderLight(TimeSpan? timeout = null) =>
        Render<LightChip>(p => p.Add(c => c.LightId, "lt1").Add(c => c.NoEventTimeout, timeout ?? TimeSpan.FromMinutes(1)));

    private IRenderedComponent<RouteChip> RenderRoute() => Render<RouteChip>(p => p.Add(c => c.RouteId, "r1"));
    private IRenderedComponent<BlockChip> RenderBlock() => Render<BlockChip>(p => p.Add(c => c.BlockId, "b1"));
    private IRenderedComponent<SignalChip> RenderSignal() => Render<SignalChip>(p => p.Add(c => c.SignalId, "M2"));
    private IRenderedComponent<ConnectionChip> RenderConnection() => Render<ConnectionChip>(p => p.Add(c => c.ConnectionId, "sim"));
    private IRenderedComponent<MovingLoco> RenderLoco() => Render<MovingLoco>(p => p.Add(c => c.LocoId, "L1"));

    /// <summary>
    /// An event for another item leaves the chip as it was (no render); one for its own item renders it. Each is waited for by a
    /// watcher added after the chip's, so once it counts the chip has had the same wake and anything it queued has run.
    /// </summary>
    private async Task AssertWakesOnlyForItsOwn<T>(IRenderedComponent<T> cut, StateKey other, RailwayEvent otherEvent, StateKey own,
                                                  RailwayEvent ownEvent) where T : IComponent {
        var otherDelivered = DeliveredAfterTheChip(other);
        var ownDelivered = DeliveredAfterTheChip(own);
        var renders = cut.RenderCount;

        await _control.RaiseAsync(otherEvent);
        Assert.That(() => otherDelivered(), Is.EqualTo(1).After(5000, 10));
        Assert.That(cut.RenderCount, Is.EqualTo(renders), "another item's event does not render the chip");

        await _control.RaiseAsync(ownEvent);
        Assert.That(() => ownDelivered(), Is.EqualTo(1).After(5000, 10));
        Assert.That(cut.RenderCount, Is.GreaterThan(renders), "its own item's event renders the chip");
    }

    private Func<int> DeliveredAfterTheChip(StateKey key) {
        var count = 0;
        _session.State!.Watch(key, () => _ = _ctx.Renderer.Dispatcher.InvokeAsync(() => count++));
        return () => count;
    }

    private static IElement Button<T>(IRenderedComponent<T> cut) where T : IComponent => cut.Find("button");
    private static IElement Chip<T>(IRenderedComponent<T> cut) where T : IComponent => cut.Find(".dcc-chip");
    private static IElement StopButton(IRenderedComponent<MovingLoco> cut) => cut.Find("button.dcc-loco-stop");

    private IReadOnlyList<NotificationMessage> Notifications() => _ctx.Services.GetRequiredService<NotificationService>().Messages.ToList();
}
