using Bunit;
using DCCRailway.Client;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Config;
using DCCRailway.Web.Components.Throttle;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Radzen;

namespace DCCRailway.Web.Test.Throttle;

/// <summary>One throttle: the loco picked and remembered, the two cabs, who else drives it, and why a loco stopped.</summary>
[TestFixture]
public class ThrottlePanelTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private static readonly LocoConfig L1 = new("l1", 3, null) {
        Name = "Geep",
        Functions = [new LocoFunction(0, "Light") { Icon = "light" }, new LocoFunction(1, "bell"), new LocoFunction(2, "Airhorn", true) { Icon = "horn" }, new LocoFunction(3, "Smoke")]
    };

    private static readonly LocoConfig L2 = new("l2", 4, null) { Road = "CN", RoadNumber = "4204" };

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private FakeDeviceStore _store = null!;
    private FakeTimeProvider _clock = null!;
    private RailwaySession _session = null!;

    [SetUp]
    public async Task SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _store = new FakeDeviceStore();
        _clock = new FakeTimeProvider();
        _ctx.Services.AddSingleton(new ThrottlePrefs(_store));
        _ctx.Services.AddSingleton<TimeProvider>(_clock);
        _ctx.Services.AddSingleton<ILogger<ThrottleDriver>>(NullLogger<ThrottleDriver>.Instance);
        _control = new FakeControl(FakeControl.SnapshotOf(locos: [L1, L2], defaultThrottleConnection: "sim")) { EchoThrottleCommands = true };
        _session = await Sessions.ReadyAsync(_ctx, _control);
    }

    [TearDown]
    public async Task TearDown() {
        await _ctx.DisposeAsync();
        await _session.DisposeAsync();
        await _control.DisposeAsync();
    }

    private IRenderedComponent<ThrottlePanel> Panel(string slot = "phone", string? suffix = null) =>
        _ctx.Render<ThrottlePanel>(p => p.Add(c => c.Slot, slot).Add(c => c.NameSuffix, suffix).AddCascadingValue(_session.State!));

    private List<(string Method, object?[] Args)> CallsTo(string method) => _control.Calls.Where(c => c.Method == method).ToList();

    private static void Release(IRenderedComponent<ThrottlePanel> cut, int value) {
        var lever = cut.Find("input.dcc-lever");
        lever.Input(value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Act(() => cut.Find("input.dcc-lever").Change(value.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    private static string Lever(IRenderedComponent<ThrottlePanel> cut) => cut.Find("input.dcc-lever").GetAttribute("value")!;

    private static string Words(IRenderedComponent<ThrottlePanel> cut) => cut.Find(".dcc-lever-words").TextContent.Trim();

    private async Task<IRenderedComponent<ThrottlePanel>> HoldingAsync(string loco, string slot = "phone", string? suffix = null, string? look = null) {
        await _store.SetAsync($"dcc.throttle.{slot}.loco", loco);
        if (look is not null) await _store.SetAsync($"dcc.throttle.{slot}.look", look);
        var cut = Panel(slot, suffix);
        cut.Eventually(() => Assert.That(cut.FindAll("input.dcc-lever"), Is.Not.Empty), Wait);
        return cut;
    }

    [Test]
    public async Task Ended_from_another_screen_it_says_so_forgets_the_loco_and_offers_the_picker() {
        var cut = await HoldingAsync("l1");
        var session = (string)CallsTo(nameof(FakeControl.TakeLocoAsync)).Single().Args[0]!;

        await _control.EndThrottleAsync(session, CancellationToken.None);
        for (var i = 0; i < 4; i++) {
            _clock.Advance(TimeSpan.FromMilliseconds(500));
            await Task.Delay(5);
        }

        cut.Eventually(() => Assert.That(cut.Find(".dcc-throttle-notice[role=status]").TextContent.Trim(), Is.EqualTo(ThrottleDriver.EndedNotice)), Wait);
        cut.Eventually(() => Assert.That(cut.FindAll("button.dcc-pick-loco"), Has.Count.EqualTo(2)), Wait);
        cut.Eventually(() => Assert.That(_store.Values.GetValueOrDefault("dcc.throttle.phone.loco"), Is.Null), Wait);
        Assert.That(CallsTo(nameof(FakeControl.OpenThrottleAsync)), Has.Count.EqualTo(1), "no new session until a loco is picked");
    }

    [Test]
    public void With_no_loco_remembered_it_shows_the_picker_and_picking_takes_the_loco_and_remembers_it() {
        var cut = Panel();
        cut.Eventually(() => Assert.That(cut.FindAll("button.dcc-pick-loco"), Has.Count.EqualTo(2)), Wait);
        Assert.That(cut.FindAll("button.dcc-pick-loco").Select(b => b.TextContent.Trim()), Has.Some.StartsWith("l1 Geep").And.Some.Contains("CN 4204"));

        Act(() => cut.FindAll("button.dcc-pick-loco").First(b => b.TextContent.Contains("l2")).Click());

        cut.Eventually(() => Assert.That(CallsTo(nameof(FakeControl.TakeLocoAsync)).Single().Args[1], Is.EqualTo("l2")), Wait);
        cut.Eventually(() => Assert.That(_store.Values.GetValueOrDefault("dcc.throttle.phone.loco"), Is.EqualTo("l2")), Wait);
        cut.Eventually(() => Assert.That(cut.Find(".dcc-simple-cab"), Is.Not.Null), Wait);
        Assert.That(CallsTo(nameof(FakeControl.OpenThrottleAsync)).Single().Args[0], Is.EqualTo("Web throttle"));
    }

    [Test]
    public async Task Drive_releases_the_held_loco_then_takes_the_new_one() {
        var cut = await HoldingAsync("l1");
        await cut.InvokeAsync(() => cut.Instance.DriveAsync("l2"));
        cut.Eventually(() => Assert.Multiple(() => {
            Assert.That(_control.Calls.Select(c => c.Method).Where(m => m is nameof(FakeControl.ReleaseLocoAsync) or nameof(FakeControl.TakeLocoAsync)),
                Is.EqualTo(new[] { nameof(FakeControl.TakeLocoAsync), nameof(FakeControl.ReleaseLocoAsync), nameof(FakeControl.TakeLocoAsync) }));
            Assert.That(CallsTo(nameof(FakeControl.TakeLocoAsync))[^1].Args[1], Is.EqualTo("l2"));
            Assert.That(_store.Values["dcc.throttle.phone.loco"], Is.EqualTo("l2"));
        }), Wait);
    }

    [Test]
    public async Task Drive_brings_the_throttle_into_view() {
        var cut = await HoldingAsync("l1");
        await cut.InvokeAsync(() => cut.Instance.DriveAsync("l2"));
        cut.Eventually(() => Assert.That(_ctx.JSInterop.VerifyFocusAsyncInvoke().Arguments, Is.Not.Empty), Wait);
    }

    [Test]
    public async Task Drive_keeps_a_moving_loco_and_says_stop_it_first() { // a stray tap on a tag must not drop a train at speed
        var cut = await HoldingAsync("l1");
        Release(cut, 40);
        cut.Eventually(() => Assert.That(Words(cut), Is.EqualTo("speed 40 of 126")), Wait);

        await cut.InvokeAsync(() => cut.Instance.DriveAsync("l2"));

        Assert.Multiple(() => {
            Assert.That(CallsTo(nameof(FakeControl.ReleaseLocoAsync)), Is.Empty);
            Assert.That(cut.Find(".dcc-drive-refused").TextContent.Trim(), Does.StartWith("Stop ").And.Contain("before driving"));
        });
    }

    [Test]
    public async Task Drive_the_loco_already_held_does_nothing() {
        var cut = await HoldingAsync("l1");
        await cut.InvokeAsync(() => cut.Instance.DriveAsync("l1"));
        Assert.That(CallsTo(nameof(FakeControl.ReleaseLocoAsync)), Is.Empty);
    }

    [Test]
    public async Task A_remembered_loco_and_look_are_restored() {
        var cut = await HoldingAsync("l2", look: "diesel");

        Assert.That(cut.Find(".dcc-diesel-cab"), Is.Not.Null);
        Assert.That(cut.Find("select.dcc-look").GetAttribute("value") ?? cut.Find("select.dcc-look option[selected]").GetAttribute("value"), Is.EqualTo("diesel"));
        Assert.That(CallsTo(nameof(FakeControl.TakeLocoAsync)).Single().Args[1], Is.EqualTo("l2"));
    }

    [Test]
    public async Task A_remembered_loco_or_look_that_is_gone_falls_back_to_the_picker_and_simple() {
        await _store.SetAsync("dcc.throttle.phone.loco", "gone");
        await _store.SetAsync("dcc.throttle.phone.look", "removed-look");

        var cut = Panel();

        cut.Eventually(() => Assert.That(cut.FindAll("button.dcc-pick-loco"), Has.Count.EqualTo(2)), Wait);
        Assert.That(CallsTo(nameof(FakeControl.TakeLocoAsync)), Is.Empty);
        Assert.That(cut.FindAll(".rz-notification-item"), Is.Empty);
        Act(() => cut.FindAll("button.dcc-pick-loco")[0].Click());
        cut.Eventually(() => Assert.That(cut.Find(".dcc-simple-cab"), Is.Not.Null), Wait);
    }

    [Test]
    public async Task Two_throttles_on_one_loco_follow_each_other_and_a_dragged_lever_ignores_the_other_until_release() {
        var a = await HoldingAsync("l1", "run-1", " 1");
        var b = await HoldingAsync("l1", "run-2", " 2");

        Release(a, 40);
        b.Eventually(() => Assert.That(Lever(b), Is.EqualTo("40")), Wait);

        Act(() => b.Find("input.dcc-lever").Input("10")); // a finger on B
        Release(a, 70);
        a.Eventually(() => Assert.That(Words(a), Is.EqualTo("speed 70 of 126")), Wait);
        Assert.That(Lever(b), Is.EqualTo("10"), "B follows its finger, not A");

        Act(() => b.Find("input.dcc-lever").Change("10"));
        a.Eventually(() => Assert.That(Lever(a), Is.EqualTo("10")), Wait);
        b.Eventually(() => Assert.That(Words(b), Is.EqualTo("speed 10 of 126")), Wait);
    }

    [Test] // R7b: the prototype's card has no Emergency stop block; Stop all is in the heading bar, and in the card at full screen
    public void The_card_has_no_emergency_block() => Assert.That(Panel().FindAll(".dcc-emergency, button.dcc-emergency-stop"), Is.Empty);

    [Test] // R7b (§1c): the step beside the arc, "STEP · FORWARD" under it; said once
    public async Task The_speed_readout_shows_the_step_and_direction() {
        var cut = await HoldingAsync("l1");
        Release(cut, 40);
        cut.Eventually(() => Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-dial-direction").TextContent.Trim(), Is.EqualTo("STEP · FORWARD"));
            Assert.That(cut.Find(".dcc-dial-speed").TextContent.Trim(), Is.EqualTo("40"));
            Assert.That(cut.FindAll(".dcc-dial-of"), Is.Empty);
        }), Wait);
        Assert.That(cut.FindAll(".dcc-direction-chip"), Is.Empty, "the simple cab says the direction in its readout, not again in the header");
        cut.Find("button.dcc-throttle-stop").Click();
        cut.Eventually(() => Assert.That(cut.Find(".dcc-dial-direction").TextContent.Trim(), Is.EqualTo("STEP · STOPPED")), Wait);
    }

    [Test] // R7b (§1c): the dial, the slider, Reverse and Forward, then Stop this train on its own line; no − and +
    public async Task The_simple_cab_is_the_prototypes() {
        var cut = await HoldingAsync("l1");
        Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-speed-step"), Is.Empty);
            Assert.That(cut.Find("button.dcc-dir-rev").TextContent.Trim(), Is.EqualTo("← Reverse"));
            Assert.That(cut.Find("button.dcc-dir-fwd").TextContent.Trim(), Is.EqualTo("Forward →"));
            Assert.That(cut.Find(".dcc-simple-cab > button.dcc-throttle-stop").TextContent.Trim(), Is.EqualTo("Stop this train"));
        });
    }

    [Test] // the mock-up's header: the loco's name, and under it its road and number and its address
    public async Task The_header_names_the_loco_and_its_road_number() {
        var cut = await HoldingAsync("l2");
        Assert.That(cut.Find(".dcc-throttle-sub").TextContent.Trim(), Is.EqualTo("CN 4204 · address 4"));
    }

    [Test] // R7b: the look and the name others see, under ⚙ "Set up this throttle"; Done closes it
    public async Task Look_and_name_are_under_the_setup_button() {
        var cut = await HoldingAsync("l1");
        var setup = cut.Find("button.dcc-throttle-setup");
        Assert.That((setup.GetAttribute("aria-label"), setup.GetAttribute("aria-expanded")), Is.EqualTo(("Set up this throttle", "false")));
        Assert.That(cut.Find(".dcc-throttle-settings").HasAttribute("hidden"), Is.True, "closed until asked");

        setup.Click();

        cut.Eventually(() => Assert.That(cut.Find("button.dcc-throttle-setup").GetAttribute("aria-expanded"), Is.EqualTo("true")), Wait);
        var settings = cut.Find(".dcc-throttle-settings");
        Assert.Multiple(() => {
            Assert.That(cut.Find("button.dcc-throttle-setup").GetAttribute("aria-expanded"), Is.EqualTo("true"));
            Assert.That(settings.QuerySelector("select.dcc-look"), Is.Not.Null);
            Assert.That(settings.QuerySelector("input.dcc-throttle-name"), Is.Not.Null);
        });
        Assert.That(settings.HasAttribute("hidden"), Is.False);
        cut.Find(".dcc-throttle-settings button.dcc-throttle-done").Click();
        Assert.That(cut.Find(".dcc-throttle-settings").HasAttribute("hidden"), Is.True);
    }

    [Test] // R7b (§1c): the head is the badge, the name and its road line, Change, ⚙ and ⤢
    public async Task The_head_has_the_badge_the_name_and_three_buttons() {
        var cut = await HoldingAsync("l2");
        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-throttle-head .dcc-badge").TextContent.Trim(), Is.EqualTo("4204"));
            Assert.That(cut.Find(".dcc-throttle-head .dcc-badge").ClassList, Does.Contain("dcc-badge--1"), "the roster's colour: second loco");
            Assert.That(cut.Find("button.dcc-change-loco").TextContent.Trim(), Is.EqualTo("Change"));
            Assert.That(cut.Find("button.dcc-throttle-full").GetAttribute("aria-label"), Is.EqualTo("Full screen"));
            Assert.That(cut.FindAll(".dcc-throttle-head button").Select(b => b.ClassList.First(c => c.StartsWith("dcc-change") || c.StartsWith("dcc-throttle-"))),
                Is.EqualTo(new[] { "dcc-change-loco", "dcc-throttle-setup", "dcc-throttle-full" }));
        });
    }

    [Test]
    public async Task The_diesel_cab_says_the_direction_in_the_header() {
        var cut = await HoldingAsync("l1", look: "diesel");
        Assert.That(cut.FindAll(".dcc-direction-chip"), Has.Count.EqualTo(1), "the diesel cab has no dial to say it");
    }

    [Test]
    public async Task The_simple_cab_has_a_dial_and_the_keys_in_pages() { // R7b: pages of 8, no heading or note (§1c)
        var cut = await HoldingAsync("l1");
        Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-simple-cab .dcc-dial"), Has.Count.EqualTo(1));
            Assert.That(cut.Find(".dcc-simple-cab .dcc-fpage-title").TextContent.Trim(), Is.EqualTo("F0–F3"));
            Assert.That(cut.FindAll(".dcc-fns-note"), Is.Empty);
        });
    }

    [Test]
    public async Task Each_throttle_names_the_others_holding_its_loco() {
        var a = await HoldingAsync("l1", "run-1", " 1");
        Assert.That(a.FindAll(".dcc-held-by"), Is.Empty, "alone: nothing said");
        var b = await HoldingAsync("l1", "run-2", " 2");

        a.Eventually(() => Assert.That(a.Find(".dcc-held-by").TextContent.Trim(), Is.EqualTo("Also driven by Web throttle 2")), Wait);
        b.Eventually(() => Assert.That(b.Find(".dcc-held-by").TextContent.Trim(), Is.EqualTo("Also driven by Web throttle 1")), Wait);
    }

    [Test]
    public async Task The_simple_cab_sends_direction_stop_and_functions_through_the_session() {
        var cut = await HoldingAsync("l1");
        Release(cut, 30);
        cut.Eventually(() => Assert.That(Words(cut), Is.EqualTo("speed 30 of 126")), Wait);

        Act(() => cut.Find("button.dcc-dir-rev").Click());
        cut.Eventually(() => Assert.That(cut.Find("button.dcc-dir-rev").GetAttribute("aria-pressed"), Is.EqualTo("true")), Wait);
        Act(() => cut.Find("button.dcc-throttle-stop").Click());
        cut.Eventually(() => Assert.That(CallsTo(nameof(FakeControl.ThrottleStopAsync)), Has.Count.EqualTo(1)), Wait);
        Act(() => cut.FindAll("button.dcc-fn")[0].Click());

        cut.Eventually(() => Assert.That(CallsTo(nameof(FakeControl.ThrottleFunctionAsync)).Single().Args[2..], Is.EqualTo(new object?[] { 0, true })), Wait);
        Assert.That(CallsTo(nameof(FakeControl.ThrottleSpeedAsync)).Select(c => (c.Args[2], c.Args[3])), Is.EqualTo(new[] { ((object?)30, (object?)null), (30, "rev") }));
        Assert.That(cut.Find("button.dcc-dir-fwd").GetAttribute("aria-pressed"), Is.EqualTo("false"));
        Assert.That(_control.Calls.Select(c => c.Method), Has.None.AnyOf("SetLocoSpeedAsync", "SetLocoFunctionAsync", "StopLocoAsync"));
    }

    [Test]
    public async Task The_diesel_cab_maps_notches_and_locks_the_reverser_while_moving() {
        var cut = await HoldingAsync("l1", look: "diesel");
        Assert.That(cut.Find("input.dcc-lever").GetAttribute("max"), Is.EqualTo("8"));

        Release(cut, 4);

        cut.Eventually(() => Assert.That(cut.Find(".dcc-diesel-speed").TextContent.Trim(), Is.EqualTo("speed 63 of 126")), Wait);
        Assert.That(CallsTo(nameof(FakeControl.ThrottleSpeedAsync)).Single().Args[2], Is.EqualTo(63));
        cut.Eventually(() => Assert.That(Words(cut), Is.EqualTo("notch 4 of 8")), Wait);
        Assert.That(cut.Find("button.dcc-dir-fwd").HasAttribute("disabled") && cut.Find("button.dcc-dir-rev").HasAttribute("disabled"), Is.True);
        Assert.That(cut.Find(".dcc-reverser").TextContent, Does.Contain("Stop to change direction"));
    }

    [Test]
    public async Task Holding_the_brake_slows_by_the_brake_rate() {
        var cut = await HoldingAsync("l1", look: "diesel");
        Release(cut, 4);
        cut.Eventually(() => Assert.That(cut.Find(".dcc-diesel-speed").TextContent.Trim(), Is.EqualTo("speed 63 of 126")), Wait);

        // Awaited: the brake's timer must exist before the clock moves, or the first step is lost on a busy renderer.
        await cut.Find("button.dcc-brake").TriggerEventAsync("onpointerdown", new PointerEventArgs());
        for (var i = 0; i < 4; i++) {
            _clock.Advance(TimeSpan.FromMilliseconds(250));
            var sent = i + 2;
            cut.Eventually(() => Assert.That(CallsTo(nameof(FakeControl.ThrottleSpeedAsync)), Has.Count.EqualTo(sent)), Wait);
        }
        Act(() => cut.Find("button.dcc-brake").TriggerEvent("onpointerup", new PointerEventArgs()));
        _clock.Advance(TimeSpan.FromSeconds(1));

        Assert.That(CallsTo(nameof(FakeControl.ThrottleSpeedAsync)).Skip(1).Select(c => c.Args[2]), Is.EqualTo(new object?[] { 58, 53, 48, 43 }));
    }

    [Test]
    public async Task Horn_sounds_while_held_and_bell_toggles() {
        var cut = await HoldingAsync("l1", look: "diesel");

        // Each step waits for the reported state, so the next event goes to the button as it is now drawn.
        Act(() => cut.Find("button.dcc-horn").TriggerEvent("onpointerdown", new PointerEventArgs()));
        cut.Eventually(() => Assert.That(cut.Find("button.dcc-horn .dcc-fn-state").TextContent.Trim(), Is.EqualTo("sounding")), Wait);
        cut.Eventually(() => Assert.That(cut.Find("button.dcc-horn").GetAttribute("aria-pressed"), Is.EqualTo("true")), Wait);
        Act(() => cut.Find("button.dcc-horn").TriggerEvent("onpointerup", new PointerEventArgs()));
        cut.Eventually(() => Assert.That(cut.Find("button.dcc-horn .dcc-fn-state").TextContent.Trim(), Is.EqualTo("hold")), Wait);
        cut.Eventually(() => Assert.That(cut.Find("button.dcc-horn").GetAttribute("aria-pressed"), Is.EqualTo("false")), Wait);
        Act(() => cut.Find("button.dcc-bell").Click());

        cut.Eventually(() => Assert.That(CallsTo(nameof(FakeControl.ThrottleFunctionAsync)).Select(c => (c.Args[2], c.Args[3])),
            Is.EqualTo(new[] { ((object?)2, (object?)true), (2, false), (1, true) })), Wait);
        Assert.That(cut.FindAll(".dcc-fns-loco button.dcc-fn .dcc-fn-label").Select(l => l.TextContent.Trim()), Is.EqualTo(new[] { "Light", "Smoke" }));
    }

    [Test]
    public async Task A_lapse_shows_why_the_loco_stopped() {
        var cut = await HoldingAsync("l1");

        _control.DropSessions();
        _clock.Advance(TimeSpan.FromSeconds(1));

        cut.Eventually(() => Assert.That(cut.Find(".dcc-throttle-notice").TextContent.Trim(),
            Is.EqualTo("The server stopped l1 Geep: this throttle did not answer for 3 seconds. It has the loco again; set a speed to drive on.")), Wait);
        Assert.That(cut.Find(".dcc-throttle-notice").GetAttribute("role"), Is.EqualTo("status"));
    }

    [Test]
    public async Task While_the_link_is_lost_every_control_is_disabled_and_speed_is_not_known() {
        var cut = await HoldingAsync("l1");
        Release(cut, 20);
        cut.Eventually(() => Assert.That(Words(cut), Is.EqualTo("speed 20 of 126")), Wait);

        await _ctx.Renderer.Dispatcher.InvokeAsync(() =>
            _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable")));

        cut.Eventually(() => Assert.That(Words(cut), Is.EqualTo("Speed not known")), Wait);
        Assert.That(cut.FindAll(".dcc-simple-cab button").All(b => b.HasAttribute("disabled")), Is.True);
    }

    [Test]
    public async Task Leaving_the_page_ends_the_session() {
        await HoldingAsync("l1");

        await _ctx.DisposeComponentsAsync();

        Assert.That(CallsTo(nameof(FakeControl.EndThrottleAsync)), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Changing_the_name_keeps_the_loco_held() {
        var cut = await HoldingAsync("l1");
        var from = _control.Calls.Count;

        Act(() => cut.Find("input.dcc-throttle-name").Change("Trevor's phone"));

        cut.Eventually(() => Assert.That(_control.Calls.Skip(from).Select(c => c.Method).Where(m => m != nameof(FakeControl.ThrottleHeartbeatAsync)),
            Is.EqualTo(new[] { nameof(FakeControl.OpenThrottleAsync), nameof(FakeControl.TakeLocoAsync), nameof(FakeControl.EndThrottleAsync) })), Wait);
        Assert.That(_store.Values["dcc.throttle.name"], Is.EqualTo("Trevor's phone"));
        Assert.That(_control.Throttles.Single().Name, Is.EqualTo("Trevor's phone"));
    }

    [Test]
    public async Task Changing_the_look_is_remembered_and_change_loco_lets_go() {
        var cut = await HoldingAsync("l1");

        Act(() => cut.Find("select.dcc-look").Change("diesel"));
        cut.Eventually(() => Assert.That(cut.Find(".dcc-diesel-cab"), Is.Not.Null), Wait);
        Act(() => cut.Find("button.dcc-change-loco").Click());

        cut.Eventually(() => Assert.That(cut.FindAll("button.dcc-pick-loco"), Has.Count.EqualTo(2)), Wait);
        Assert.That(_store.Values["dcc.throttle.phone.look"], Is.EqualTo("diesel"));
        Assert.That(CallsTo(nameof(FakeControl.ReleaseLocoAsync)), Has.Count.EqualTo(1));
        Assert.That(_store.Values.ContainsKey("dcc.throttle.phone.loco"), Is.False);
    }

    [Test]
    public async Task While_the_link_is_lost_the_loco_cannot_be_changed_and_the_name_is_kept() {
        var cut = await HoldingAsync("l1");

        await _ctx.Renderer.Dispatcher.InvokeAsync(() =>
            _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable")));

        cut.Eventually(() => Assert.That(cut.Find("button.dcc-change-loco").HasAttribute("disabled"), Is.True), Wait);
        Assert.That(cut.Find("input.dcc-throttle-name").HasAttribute("disabled"), Is.True);
    }

    [Test]
    public async Task A_change_loco_that_fails_keeps_the_loco_remembered() {
        var cut = await HoldingAsync("l1");
        _control.OnThrottle = (method, _) =>
            method == nameof(FakeControl.ReleaseLocoAsync) ? throw new InvalidOperationException("server unavailable") : Task.CompletedTask;

        Act(() => cut.Find("button.dcc-change-loco").Click());

        cut.Eventually(() => Assert.That(CallsTo(nameof(FakeControl.ReleaseLocoAsync)), Has.Count.EqualTo(1)), Wait);
        cut.Eventually(() => Assert.That(_store.Values.GetValueOrDefault("dcc.throttle.phone.loco"), Is.EqualTo("l1")), Wait);
        Assert.That(cut.FindAll("input.dcc-lever"), Has.Count.EqualTo(1), "still driving l1");
    }

    [Test]
    public async Task The_brake_stops_when_the_link_is_lost() {
        var cut = await HoldingAsync("l1", look: "diesel");
        Release(cut, 4);
        cut.Eventually(() => Assert.That(cut.Find(".dcc-diesel-speed").TextContent.Trim(), Is.EqualTo("speed 63 of 126")), Wait);
        Act(() => cut.Find("button.dcc-brake").TriggerEvent("onpointerdown", new PointerEventArgs()));
        // The brake's timer may start after the first advance on a busy machine: move the clock on until it has braked once.
        cut.Eventually(() => {
            _clock.Advance(TimeSpan.FromMilliseconds(250));
            Assert.That(CallsTo(nameof(FakeControl.ThrottleSpeedAsync)), Has.Count.GreaterThanOrEqualTo(2));
        }, Wait);

        await _ctx.Renderer.Dispatcher.InvokeAsync(() =>
            _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable")));
        cut.Eventually(() => Assert.That(cut.Find("button.dcc-brake").HasAttribute("disabled"), Is.True), Wait);
        await Task.Delay(50); // any send already under way lands before the count is taken
        var sent = CallsTo(nameof(FakeControl.ThrottleSpeedAsync)).Count;
        for (var i = 0; i < 8; i++) {
            _clock.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(5);
        }

        Assert.That(CallsTo(nameof(FakeControl.ThrottleSpeedAsync)), Has.Count.EqualTo(sent), "nothing sent once the link is lost");
    }

    // ---- R7b: kinds

    [Test]
    public async Task The_functions_look_draws_only_stop_and_the_keys() {
        await _store.SetAsync("dcc.throttle.phone.loco", "l1");
        await _store.SetAsync("dcc.throttle.phone.look", ThrottleLooks.Functions);
        var cut = Panel();

        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-functions-cab"), Has.Count.EqualTo(1)), Wait);
        Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-functions-cab button.dcc-throttle-stop"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll(".dcc-functions-cab button.dcc-fn"), Is.Not.Empty);
            Assert.That(cut.FindAll("input.dcc-lever"), Is.Empty);
        });
    }

    // ---- R7b: full screen (§5b)

    private const string ThrottleJs = "./_content/DCCRailway.Web/js/throttle.js";

    [Test]
    public async Task Full_screen_marks_the_card_and_shows_stop_all_and_leave() {
        var module = _ctx.JSInterop.SetupModule(ThrottleJs);
        var cut = await HoldingAsync("l1");

        cut.Find("button.dcc-throttle-full").Click();

        cut.Eventually(() => Assert.That(cut.Find("section.dcc-throttle").ClassList, Does.Contain("dcc-throttle--full")), Wait);
        Assert.Multiple(() => {
            Assert.That(cut.Find("button.dcc-throttle-full").GetAttribute("aria-label"), Is.EqualTo("Leave full screen"));
            Assert.That(cut.Find(".dcc-throttle-head button.dcc-stop-all").TextContent.Trim(), Is.EqualTo("Stop all"));
            Assert.That(module.Invocations.Select(v => v.Identifier), Does.Contain("enter"), "the screen kept awake");
        });

        cut.Find(".dcc-throttle-head button.dcc-stop-all").Click();
        cut.Eventually(() => Assert.That(CallsTo(nameof(FakeControl.EmergencyStopAllAsync)), Has.Count.EqualTo(1)), Wait);

        cut.Find("button.dcc-throttle-full").Click();
        cut.Eventually(() => Assert.That(cut.Find("section.dcc-throttle").ClassList, Does.Not.Contain("dcc-throttle--full")), Wait);
        Assert.That(module.Invocations.Select(v => v.Identifier), Does.Contain("leave"));
        Assert.That(cut.FindAll(".dcc-throttle-head button.dcc-stop-all"), Is.Empty, "out of full screen the heading bar has Stop all");
    }

    [Test]
    public async Task Escape_leaves_full_screen() {
        var module = _ctx.JSInterop.SetupModule(ThrottleJs);
        var cut = await HoldingAsync("l1");
        cut.Find("button.dcc-throttle-full").Click();
        cut.Eventually(() => Assert.That(cut.Find("section.dcc-throttle").ClassList, Does.Contain("dcc-throttle--full")), Wait);

        cut.Find("section.dcc-throttle").KeyDown(new KeyboardEventArgs { Key = "Escape" });

        cut.Eventually(() => Assert.That(cut.Find("section.dcc-throttle").ClassList, Does.Not.Contain("dcc-throttle--full")), Wait);
        Assert.That(module.Invocations.Select(v => v.Identifier), Does.Contain("leave"));
    }

    [Test]
    public async Task Full_screen_keeps_stop_all_and_leave_with_the_link_down() {
        _ctx.JSInterop.SetupModule(ThrottleJs);
        var cut = await HoldingAsync("l1");
        cut.Find("button.dcc-throttle-full").Click();

        await _ctx.Renderer.Dispatcher.InvokeAsync(() =>
            _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable")));

        cut.Eventually(() => Assert.That(cut.Find("input.dcc-lever").HasAttribute("disabled"), Is.True), Wait);
        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-throttle-head button.dcc-stop-all").HasAttribute("disabled"), Is.False, "the safety button still tries");
            Assert.That(cut.Find("button.dcc-throttle-full").HasAttribute("disabled"), Is.False, "full screen can always be left");
        });
    }

    [Test]
    public async Task Leaving_the_page_leaves_full_screen() {
        var module = _ctx.JSInterop.SetupModule(ThrottleJs);
        var cut = await HoldingAsync("l1");
        cut.Find("button.dcc-throttle-full").Click();
        cut.Eventually(() => Assert.That(module.Invocations.Select(v => v.Identifier), Does.Contain("enter")), Wait);

        await _ctx.Renderer.Dispatcher.InvokeAsync(() => cut.Instance.DisposeAsync().AsTask());

        Assert.That(module.Invocations.Select(v => v.Identifier), Does.Contain("leave"));
    }

    [Test]
    public void Full_screen_is_offered_only_with_a_loco() => Assert.That(Panel().FindAll("button.dcc-throttle-full"), Is.Empty);

    [Test] // review I1 and I2: the whole page goes full screen (so toasts and the link banner still show), and the browser leaving it is heard
    public async Task Full_screen_is_the_page_and_the_browser_leaving_it_is_heard() {
        var module = _ctx.JSInterop.SetupModule(ThrottleJs);
        var cut = await HoldingAsync("l1");
        cut.Find("button.dcc-throttle-full").Click();
        cut.Eventually(() => Assert.That(module.Invocations.Select(v => v.Identifier), Does.Contain("enter")), Wait);
        var enter = module.Invocations.First(v => v.Identifier == "enter");
        Assert.That(enter.Arguments, Has.Count.EqualTo(1));
        Assert.That(enter.Arguments[0], Is.Not.InstanceOf<Microsoft.AspNetCore.Components.ElementReference>(), "not the card alone");

        await cut.InvokeAsync(() => cut.Instance.BrowserLeftFullScreen()); // as throttle.js calls it on fullscreenchange

        cut.Eventually(() => Assert.That(cut.Find("section.dcc-throttle").ClassList, Does.Not.Contain("dcc-throttle--full")), Wait);
        Assert.That(module.Invocations.Select(v => v.Identifier), Does.Contain("leave"), "the wake lock let go");
    }
}
