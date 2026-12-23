using AngleSharp.Dom;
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

/// <summary>R7c: the diesel cab (prototype §1d): handles that drive through the server's momentum and brake, the horn, bell, aux and
/// light switches, the side buttons, the display, and More functions.</summary>
[TestFixture]
public class DieselCabTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private static readonly LocoConfig L1 = new("l1", 3, null) {
        Name = "GP9", RoadNumber = "4204",
        Functions = [new LocoFunction(0, "Headlight"), new LocoFunction(1, "Bell"), new LocoFunction(2, "Horn", true),
                     new LocoFunction(3, "Comp"), new LocoFunction(4, "Dynamic brake"), new LocoFunction(6, "Dim")]
    };

    private static readonly LocoConfig L2 = new("l2", 4, null) { Functions = [new LocoFunction(0, "Headlight")] };

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private FakeDeviceStore _store = null!;
    private RailwaySession _session = null!;

    [SetUp]
    public async Task SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _store = new FakeDeviceStore();
        _ctx.Services.AddSingleton(new ThrottlePrefs(_store));
        _ctx.Services.AddSingleton(new DieselSetups(_store));
        _ctx.Services.AddSingleton<TimeProvider>(new FakeTimeProvider());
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

    private async Task<IRenderedComponent<ThrottlePanel>> CabAsync() {
        await _store.SetAsync("dcc.throttle.phone.loco", "l1");
        await _store.SetAsync("dcc.throttle.phone.look", "diesel");
        var cut = _ctx.Render<ThrottlePanel>(p => p.Add(c => c.Slot, "phone").AddCascadingValue(_session.State!));
        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-dcab button.dcc-handle-stop:not([disabled])"), Is.Not.Empty), Wait);
        return cut;
    }

    private List<(string Method, object?[] Args)> CallsTo(string method) => _control.Calls.Where(c => c.Method == method).ToList();

    private static IElement Stop(IRenderedComponent<ThrottlePanel> cut, string handle, string value) =>
        cut.Find($"[role=radiogroup][aria-label='{handle}'] button.dcc-handle-stop[data-value='{value}']");

    private static void Choose(IRenderedComponent<ThrottlePanel> cut, string handle, string value) => Act(() => Stop(cut, handle, value).Click());

    private object?[] LastDrive() => CallsTo(nameof(FakeControl.ThrottleDriveAsync)).Last().Args;

    [Test]
    public async Task The_cab_has_the_prototypes_controls() {
        var cut = await CabAsync();
        Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-dcab [role=radiogroup]").Select(g => g.GetAttribute("aria-label")),
                Is.EqualTo(new[] { "Throttle", "Reverser", "Brake", "Rear lights", "Front lights" }));
            Assert.That(cut.FindAll("[aria-label=Throttle] .dcc-handle-stop").Select(b => b.TextContent.Trim()),
                Is.EqualTo(new[] { "8", "7", "6", "5", "4", "3", "2", "1", "IDLE" }));
            Assert.That(cut.FindAll("[aria-label=Reverser] .dcc-handle-stop").Select(b => b.TextContent.Trim()), Is.EqualTo(new[] { "REV", "N", "FWD" }));
            Assert.That(cut.FindAll("[aria-label=Brake] .dcc-handle-stop").Select(b => b.TextContent.Trim()), Is.EqualTo(new[] { "REL", "MIN", "SVC", "FULL", "EMERG" }));
            Assert.That(cut.Find("button.dcc-dcab-aux").TextContent.Trim(), Is.EqualTo("DYNAMIC BRAKE"));
            Assert.That(cut.Find("button.dcc-dcab-horn").TextContent.Trim(), Is.EqualTo("HORN · pull"));
            Assert.That(cut.Find("output.dcc-dcab-lcd").TextContent, Does.StartWith("4204 GP9"));
            Assert.That(cut.FindAll(".dcc-dcab-side--left button.dcc-dcab-fn").Select(b => b.TextContent.Trim()), Is.EqualTo(new[] { "F3 COMP" }).Or.Contains("F3 COMP"));
            Assert.That(cut.Find("button.dcc-dcab-more").TextContent.Trim(), Is.EqualTo("More functions (F0–F6) ›"));
            Assert.That(cut.Find(".dcc-dcab-link").ClassList, Does.Contain("dcc-lamp--on"));
        });
    }

    [Test]
    public async Task A_notch_drives_the_server_to_its_share_of_top_speed() {
        var cut = await CabAsync();
        Choose(cut, "Reverser", "fwd");
        Choose(cut, "Throttle", "4");

        cut.Eventually(() => Assert.That(LastDrive()[2..], Is.EqualTo(new object?[] { 63, "fwd", 4, "release" })), Wait);
        cut.Eventually(() => Assert.That(Stop(cut, "Throttle", "4").GetAttribute("aria-checked"), Is.EqualTo("true")), Wait);
        cut.Eventually(() => Assert.That(cut.Find("output.dcc-dcab-lcd").TextContent, Does.Contain("N4")), Wait);
    }

    [Test]
    public async Task The_brake_positions_send_their_words() {
        var cut = await CabAsync();
        Choose(cut, "Reverser", "fwd");
        Choose(cut, "Throttle", "8");
        Choose(cut, "Brake", "service");
        cut.Eventually(() => Assert.That(LastDrive()[2..], Is.EqualTo(new object?[] { 126, "fwd", 4, "service" })), Wait);
        Choose(cut, "Brake", "full");
        cut.Eventually(() => Assert.That(LastDrive()[5], Is.EqualTo("full")), Wait);
        cut.Eventually(() => Assert.That(cut.Find("output.dcc-dcab-lcd").TextContent, Does.Contain("BRAKE FULL")), Wait);
    }

    [Test]
    public async Task Emergency_stops_and_idles_the_throttle() {
        var cut = await CabAsync();
        Choose(cut, "Reverser", "fwd");
        Choose(cut, "Throttle", "5");
        Choose(cut, "Brake", "emergency");

        cut.Eventually(() => Assert.That(LastDrive()[5], Is.EqualTo("emergency")), Wait);
        cut.Eventually(() => Assert.That(Stop(cut, "Throttle", "0").GetAttribute("aria-checked"), Is.EqualTo("true")), Wait);
    }

    [Test]
    public async Task The_reverser_is_locked_while_moving_but_neutral_is_not() {
        var cut = await CabAsync();
        var session = (string)CallsTo(nameof(FakeControl.TakeLocoAsync)).Single().Args[0]!;
        await _ctx.Renderer.Dispatcher.InvokeAsync(() => _control.ThrottleSpeedAsync(session, "l1", 30, "fwd", CancellationToken.None));

        cut.Eventually(() => Assert.That(Stop(cut, "Reverser", "rev").HasAttribute("disabled"), Is.True), Wait);
        Assert.That(Stop(cut, "Reverser", "n").HasAttribute("disabled"), Is.False);
        Assert.That(Stop(cut, "Reverser", "fwd").GetAttribute("aria-checked"), Is.EqualTo("true"));

        Choose(cut, "Reverser", "n");

        cut.Eventually(() => Assert.That(LastDrive()[2..4], Is.EqualTo(new object?[] { 0, "fwd" })), Wait);
    }

    [Test]
    public async Task The_horn_sounds_while_held() {
        var cut = await CabAsync();
        Act(() => cut.Find("button.dcc-dcab-horn").TriggerEvent("onpointerdown", new PointerEventArgs()));
        cut.Eventually(() => Assert.That(CallsTo(nameof(FakeControl.ThrottleFunctionAsync)).Last().Args[2..], Is.EqualTo(new object?[] { 2, true })), Wait);
        Act(() => cut.Find("button.dcc-dcab-horn").TriggerEvent("onpointerup", new PointerEventArgs()));
        cut.Eventually(() => Assert.That(CallsTo(nameof(FakeControl.ThrottleFunctionAsync)).Last().Args[2..], Is.EqualTo(new object?[] { 2, false })), Wait);
    }

    [Test]
    public async Task A_light_switch_sends_its_functions() {
        var cut = await CabAsync();
        Choose(cut, "Front lights", "dim");
        cut.Eventually(() => Assert.That(CallsTo(nameof(FakeControl.ThrottleFunctionAsync)).Select(c => (c.Args[2], c.Args[3])),
            Is.EqualTo(new (object?, object?)[] { (0, true), (6, true) })), Wait);
    }

    [Test]
    public async Task A_control_without_a_function_says_set_in_setup() {
        var cut = await CabAsync();
        var rear = cut.FindAll("[aria-label='Rear lights'] .dcc-handle-stop");
        Assert.Multiple(() => {
            Assert.That(rear.All(b => b.HasAttribute("disabled")), Is.True);
            Assert.That(cut.Find("[aria-label='Rear lights']").GetAttribute("title"), Is.EqualTo("Set in ⚙"));
        });
    }

    [Test]
    public async Task More_functions_opens_the_pages_and_back_returns() {
        var cut = await CabAsync();
        Act(() => cut.Find("button.dcc-dcab-more").Click());
        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-dcab .dcc-fpage"), Has.Count.EqualTo(1)), Wait);
        Assert.Multiple(() => {
            Assert.That(cut.Find("button.dcc-dcab-back").TextContent.Trim(), Is.EqualTo("‹ Back to the cab"));
            Assert.That(cut.FindAll("output.dcc-dcab-lcd"), Has.Count.EqualTo(1), "the display stays");
            Assert.That(cut.FindAll("[aria-label=Throttle]"), Is.Empty);
        });
        Act(() => cut.Find("button.dcc-dcab-back").Click());
        cut.Eventually(() => Assert.That(cut.FindAll("[aria-label=Throttle]"), Has.Count.EqualTo(1)), Wait);
    }

    [Test]
    public async Task With_the_link_down_nothing_is_sent() {
        var cut = await CabAsync();
        await _ctx.Renderer.Dispatcher.InvokeAsync(() =>
            _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable")));

        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-dcab button.dcc-handle-stop").All(b => b.HasAttribute("disabled")), Is.True), Wait);
        Assert.That(cut.Find(".dcc-dcab-link").ClassList, Does.Contain("dcc-lamp--off"));
        var sent = CallsTo(nameof(FakeControl.ThrottleDriveAsync)).Count;
        Act(() => Stop(cut, "Throttle", "4").Click());
        Assert.That(CallsTo(nameof(FakeControl.ThrottleDriveAsync)), Has.Count.EqualTo(sent));
    }

    [Test]
    public async Task Full_screen_has_the_fn_key_and_it_opens_the_functions() {
        var cut = await CabAsync();
        Assert.That(cut.FindAll("button.dcc-dcab-fnkey"), Is.Empty, "only in full screen");
        Assert.That(cut.Find("section.dcc-throttle").ClassList, Does.Contain("dcc-throttle--diesel"));

        Act(() => cut.Find("button.dcc-throttle-full").Click());
        cut.Eventually(() => Assert.That(cut.FindAll("button.dcc-dcab-fnkey"), Has.Count.EqualTo(1)), Wait);
        Act(() => cut.Find("button.dcc-dcab-fnkey").Click());

        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-dcab .dcc-fpage"), Has.Count.EqualTo(1)), Wait);
    }

    private string Session() => (string)CallsTo(nameof(FakeControl.TakeLocoAsync)).Last().Args[0]!;

    private Task ReportAsync(int speed, string way) =>
        _ctx.Renderer.Dispatcher.InvokeAsync(() => _control.ThrottleSpeedAsync(Session(), CallsTo(nameof(FakeControl.TakeLocoAsync)).Last().Args[1]!.ToString()!, speed, way, CancellationToken.None));

    private Task LinkAsync(ConnectionState state) => _ctx.Renderer.Dispatcher.InvokeAsync(() =>
        _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, state, state == ConnectionState.Faulted ? "server unavailable" : null)));

    [Test] // review I1: a stop from elsewhere (Stop all, another screen) idles the notch, so the next touch cannot restart the train
    public async Task A_stop_from_elsewhere_idles_the_notch_and_the_brake_does_not_restart_it() {
        var cut = await CabAsync();
        Choose(cut, "Reverser", "fwd");
        Choose(cut, "Throttle", "5");
        await ReportAsync(79, "fwd");
        cut.Eventually(() => Assert.That(cut.Find("output.dcc-dcab-lcd").TextContent, Does.Contain("79")), Wait);

        await ReportAsync(0, "fwd"); // Stop all

        cut.Eventually(() => Assert.That(Stop(cut, "Throttle", "0").GetAttribute("aria-checked"), Is.EqualTo("true")), Wait);
        Choose(cut, "Brake", "release");
        cut.Eventually(() => Assert.That(LastDrive()[2], Is.EqualTo(0)), Wait);
    }

    [Test] // review I1 / Focus 2: when the link returns the handles show the server's speed again
    public async Task When_the_link_returns_the_notch_follows_the_server() {
        var cut = await CabAsync();
        Choose(cut, "Reverser", "fwd");
        Choose(cut, "Throttle", "8");
        await LinkAsync(ConnectionState.Faulted);
        cut.Eventually(() => Assert.That(Stop(cut, "Throttle", "4").HasAttribute("disabled"), Is.True), Wait);

        await LinkAsync(ConnectionState.Connected);

        cut.Eventually(() => Assert.That(Stop(cut, "Throttle", "0").GetAttribute("aria-checked"), Is.EqualTo("true")), Wait); // the loco reports 0
    }

    [Test] // review I3: arrows step from the chosen stop, and only the chosen stop is a tab stop
    public async Task Arrow_keys_step_from_the_chosen_stop() {
        var cut = await CabAsync();
        var rel = Stop(cut, "Brake", "release");
        Act(() => rel.KeyDown(new KeyboardEventArgs { Key = "ArrowRight" }));
        cut.Eventually(() => Assert.That(LastDrive()[5], Is.EqualTo("minimum")), Wait);
        Act(() => Stop(cut, "Brake", "release").KeyDown(new KeyboardEventArgs { Key = "ArrowRight" })); // focus was left behind
        cut.Eventually(() => Assert.That(LastDrive()[5], Is.EqualTo("service")), Wait);
        Assert.That(cut.FindAll("[aria-label=Brake] .dcc-handle-stop").Select(b => b.GetAttribute("tabindex")),
            Is.EqualTo(new[] { "-1", "-1", "0", "-1", "-1" }));
    }

    [Test] // review M3 (re-graded): a new loco whose way is not known starts in N, not in the last loco's way
    public async Task A_new_loco_starts_in_neutral() {
        var cut = await CabAsync();
        Choose(cut, "Reverser", "rev");
        Act(() => cut.Find("button.dcc-change-loco").Click());
        cut.Eventually(() => Assert.That(cut.FindAll("button.dcc-pick-loco"), Is.Not.Empty), Wait);
        Act(() => cut.FindAll("button.dcc-pick-loco").First(b => b.TextContent.Contains("l2")).Click());
        cut.Eventually(() => Assert.That(cut.Find("output.dcc-dcab-lcd").TextContent, Does.StartWith("4 l2")), Wait); // the badge (its address) then its id
        cut.Eventually(() => Assert.That(Stop(cut, "Reverser", "n").GetAttribute("aria-checked"), Is.EqualTo("true")), Wait);
    }

    [Test] // review M4 (re-graded): a horn held when the link drops does not stick
    public async Task A_horn_held_through_a_link_drop_sounds_again_after() {
        var cut = await CabAsync();
        Act(() => cut.Find("button.dcc-dcab-horn").TriggerEvent("onpointerdown", new PointerEventArgs()));
        cut.Eventually(() => Assert.That(CallsTo(nameof(FakeControl.ThrottleFunctionAsync)), Has.Count.EqualTo(1)), Wait);
        await LinkAsync(ConnectionState.Faulted);
        cut.Eventually(() => Assert.That(cut.Find("button.dcc-dcab-horn").HasAttribute("disabled"), Is.True), Wait);
        await LinkAsync(ConnectionState.Connected);
        cut.Eventually(() => Assert.That(cut.Find("button.dcc-dcab-horn").HasAttribute("disabled"), Is.False), Wait);

        Act(() => cut.Find("button.dcc-dcab-horn").TriggerEvent("onpointerdown", new PointerEventArgs()));

        cut.Eventually(() => Assert.That(CallsTo(nameof(FakeControl.ThrottleFunctionAsync)).Last().Args[2..], Is.EqualTo(new object?[] { 2, true })), Wait);
        Assert.That(CallsTo(nameof(FakeControl.ThrottleFunctionAsync)), Has.Count.EqualTo(2));
    }

    [Test] // review M1 (re-graded): knocked into N while rolling, the same way can be taken again
    public async Task Neutral_while_rolling_can_go_back_into_the_same_gear() {
        var cut = await CabAsync();
        await ReportAsync(30, "fwd");
        cut.Eventually(() => Assert.That(Stop(cut, "Reverser", "fwd").GetAttribute("aria-checked"), Is.EqualTo("true")), Wait);
        Choose(cut, "Reverser", "n");
        cut.Eventually(() => Assert.That(Stop(cut, "Reverser", "n").GetAttribute("aria-checked"), Is.EqualTo("true")), Wait);
        Assert.Multiple(() => {
            Assert.That(Stop(cut, "Reverser", "fwd").HasAttribute("disabled"), Is.False);
            Assert.That(Stop(cut, "Reverser", "rev").HasAttribute("disabled"), Is.True);
        });
    }

    [Test] // review I2: the full-screen cab leaves the notices their own tinted box and text, readable in light styles
    public void Full_screen_notices_keep_their_own_colours() {
        var css = File.ReadAllText(Path.Combine(Repo.Root, "src", "DCCRailway.Web", "wwwroot", "css", "dcc.css"));
        var rules = System.Text.RegularExpressions.Regex.Matches(css, @"([^{}]*)\{([^{}]*)\}")
            .Where(m => m.Groups[1].Value.Contains("dcc-throttle--full") && m.Groups[1].Value.Contains("dcc-throttle-notice"));
        Assert.That(rules.Where(m => m.Groups[2].Value.Contains("color:")).Select(m => m.Value.Trim()), Is.Empty);
    }
}
