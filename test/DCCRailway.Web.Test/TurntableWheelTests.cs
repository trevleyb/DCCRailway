using System.Globalization;
using AngleSharp.Dom;
using Bunit;
using DCCRailway.Client;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Components;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>The turntable wheel: its bays as buttons round the pit, the bridge, the words, and turning it.</summary>
[TestFixture]
public class TurntableWheelTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _control = new FakeControl(Demo());
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    /// <summary>Eight bays 45° apart on connection nce, bay 3 named Roundhouse 3.</summary>
    private static readonly TurntableConfig Tt = new("tt") {
        Name = "Roundhouse turntable", Connection = "nce", Steps = 8,
        Bays = Enumerable.Range(1, 8).Select(n => new TurntableBay(n) {
            Name = n == 3 ? "Roundhouse 3" : null, Address = 300 + (n + 1) / 2,
            State = n % 2 == 1 ? DCCTurnoutState.Closed : DCCTurnoutState.Thrown
        }).ToList()
    };

    private static RailwaySnapshot Demo(int? at = null, ConnectionState nce = ConnectionState.Connected, TurntableConfig? tt = null) {
        tt ??= Tt;
        var snapshot = FakeControl.SnapshotOf(connections: [new ConnectionConfig { Id = "nce", Plugin = "Simulator" }]);
        return snapshot with {
            Config = snapshot.Config with { Turntables = [tt] },
            Connections = snapshot.Connections.Select(c => c with { State = nce }).ToList(),
            Turntables = [new TurntableSnapshot(tt.Id, at)]
        };
    }

    [Test]
    public async Task Each_bay_is_a_named_button_at_its_angle() {
        var cut = await WheelAsync();

        var bays = cut.FindAll(".dcc-wheel-bay");
        Assert.That(bays.Select(b => b.GetAttribute("aria-label")), Is.EqualTo(Enumerable.Range(1, 8).Select(n => n == 3 ? "Turn to step 3, Roundhouse 3" : $"Turn to step {n}")));
        var (x1, y1) = Centre(bays[0]);
        var (x3, y3) = Centre(bays[2]);
        Assert.That((x1, y1 < 50), Is.EqualTo((50.0, true)), "bay 1 is above the centre");
        Assert.That((x3 > 50, Math.Round(y3, 1)), Is.EqualTo((true, 50.0)), "bay 3 is to its right");
    }

    [Test]
    public async Task The_words_say_where_it_is() {
        var cut = await WheelAsync();
        Assert.That(Words(cut), Is.EqualTo("Position not known"));

        _control.State = Demo(at: 3);
        await _control.RaiseAsync(new TurntableChanged("tt", 3));

        cut.WaitForAssertion(() => {
            Assert.That(Words(cut), Is.EqualTo("At step 3 · Roundhouse 3"));
            Assert.That(Bay(cut, 3).GetAttribute("aria-pressed"), Is.EqualTo("true"));
            Assert.That(Bay(cut, 1).GetAttribute("aria-pressed"), Is.EqualTo("false"));
        }, Wait);
    }

    [Test]
    public async Task Tapping_a_bay_turns_it() {
        var cut = await WheelAsync();

        await cut.InvokeAsync(() => Bay(cut, 4).Click());

        cut.WaitForAssertion(() => Assert.That(_control.Calls.Any(c => c.Method == "TurnTurntableAsync" && Equals(c.Args[0], "tt") && Equals(c.Args[1], 4)), Is.True), Wait);
        Assert.That(Words(cut), Is.EqualTo("Turning to step 4…"));

        _control.State = Demo(at: 4);
        await _control.RaiseAsync(new TurntableChanged("tt", 4));
        cut.WaitForAssertion(() => Assert.That(Words(cut), Is.EqualTo("At step 4")), Wait);
    }

    [Test]
    public async Task A_refusal_says_why() {
        _control.OnCall = method => method == "TurnTurntableAsync" ? throw new InvalidOperationException("the command station did not answer") : Task.CompletedTask;
        var cut = await WheelAsync();

        await cut.InvokeAsync(() => Bay(cut, 2).Click());

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-wheel-error").TextContent.Trim(), Is.EqualTo("Not turned: the command station did not answer")), Wait);
        Assert.That(Words(cut), Is.EqualTo("Position not known"));
    }

    [Test]
    public async Task The_link_lost_disables_the_bays_and_says_why() {
        var cut = await WheelAsync();

        await _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable"));

        cut.WaitForAssertion(() => {
            Assert.That(cut.FindAll(".dcc-wheel-bay").All(b => b.HasAttribute("disabled")), Is.True);
            Assert.That(cut.Find(".dcc-wheel-reason").TextContent.Trim(), Is.EqualTo("Not connected to the server"));
        }, Wait);
    }

    [Test]
    public async Task A_connection_down_says_why() {
        _control.State = Demo(nce: ConnectionState.Faulted);
        var cut = await WheelAsync();

        Assert.That(cut.FindAll(".dcc-wheel-bay").All(b => b.HasAttribute("disabled")), Is.True);
        Assert.That(cut.Find(".dcc-wheel-reason").TextContent.Trim(), Is.EqualTo("Connection nce is not connected"));
    }

    [Test]
    public async Task Bays_close_together_do_not_overlap() {
        var close = Tt with { Steps = 72, Bays = [new TurntableBay(1) { Address = 1 }, new TurntableBay(2) { Address = 2 }] };
        _control.State = Demo(tt: close);
        var cut = await WheelAsync(close);

        var (x1, y1) = Centre(Bay(cut, 1));
        var (x2, y2) = Centre(Bay(cut, 2));
        // At the widest, 320 px: 1% is 3.2 px; a bay is 44 px across.
        var apart = Math.Sqrt(Math.Pow((x2 - x1) * 3.2, 2) + Math.Pow((y2 - y1) * 3.2, 2));
        Assert.That(apart, Is.GreaterThanOrEqualTo(44), "their centres at least a bay apart");
    }

    // Final review I1: bays were pushed only clear of the bay before them, never round past 359 to 0, and a crowd ran on past 360.
    [TestCase(new[] { 0, 355 })]
    [TestCase(new[] { 350, 0, 10 })]
    [TestCase(new[] { 0, 15, 30, 45, 60, 75, 90, 105, 120, 135, 150, 165, 180, 195, 210, 225, 240, 255, 270, 285, 300, 315, 330, 345 })]
    public async Task No_two_bays_overlap_anywhere_round_the_rim(int[] angles) {
        var tt = Tt with { Steps = 72, Bays = angles.Select((a, i) => new TurntableBay(a / 5 + 1) { Address = i + 1 }).ToList() };
        _control.State = Demo(tt: tt);
        var cut = await WheelAsync(tt);

        var bays = cut.FindAll(".dcc-wheel-bay").Select(b => (Centre: Centre(b), Size: Size(b))).ToList();
        for (var i = 0; i < bays.Count; i++)
            for (var j = i + 1; j < bays.Count; j++) {
                var apart = Math.Sqrt(Math.Pow(bays[i].Centre.X - bays[j].Centre.X, 2) + Math.Pow(bays[i].Centre.Y - bays[j].Centre.Y, 2));
                Assert.That(apart, Is.GreaterThanOrEqualTo(Math.Max(bays[i].Size, bays[j].Size) - 0.01), $"bays {i + 1} and {j + 1}");
            }
    }

    [Test] // final review I2: a different change while turning left every bay off until the page was reloaded
    public async Task A_turn_that_ends_elsewhere_frees_the_wheel() {
        var cut = await WheelAsync();
        await cut.InvokeAsync(() => Bay(cut, 4).Click());
        cut.WaitForAssertion(() => Assert.That(Words(cut), Is.EqualTo("Turning to step 4…")), Wait);

        _control.State = Demo(at: 6); // turned elsewhere meanwhile, from a hand cab
        await _control.RaiseAsync(new TurntableChanged("tt", 6));

        cut.WaitForAssertion(() => {
            Assert.That(Words(cut), Is.EqualTo("At step 6"));
            Assert.That(Bay(cut, 2).HasAttribute("disabled"), Is.False);
        }, Wait);
    }

    [Test]
    public async Task A_turn_never_seen_stops_waiting_and_says_so() {
        TurntableWheel.AnswerWait = TimeSpan.FromMilliseconds(200);
        try {
            var cut = await WheelAsync();
            await cut.InvokeAsync(() => Bay(cut, 4).Click());

            // Waits on the state, not an assertion: NUnit counts an assertion that fails while waiting.
            cut.WaitForState(() => cut.FindAll(".dcc-wheel-error").Count > 0, Wait);
            Assert.That(Words(cut), Is.EqualTo("Position not known"));
            Assert.That(cut.Find(".dcc-wheel-error").TextContent.Trim(), Is.EqualTo("Step 4 was sent, but the turntable was not seen to get there"));
        } finally {
            TurntableWheel.AnswerWait = TurntableWheel.DefaultAnswerWait;
        }
    }

    [Test] // final review M6: disabling every bay while turning dropped the keyboard focus
    public async Task Turning_keeps_the_bays_focusable_and_takes_no_second_turn() {
        var cut = await WheelAsync();
        await cut.InvokeAsync(() => Bay(cut, 4).Click());

        cut.WaitForAssertion(() => Assert.That(Bay(cut, 4).GetAttribute("aria-disabled"), Is.EqualTo("true")), Wait);
        Assert.That(Bay(cut, 4).HasAttribute("disabled"), Is.False);
        await cut.InvokeAsync(() => Bay(cut, 5).Click());
        Assert.That(_control.Calls.Count(c => c.Method == "TurnTurntableAsync"), Is.EqualTo(1));
    }

    [Test]
    public async Task The_preview_sends_nothing() {
        var cut = await WheelAsync(interactive: false);

        Assert.That(cut.FindAll(".dcc-wheel-bay").All(b => b.HasAttribute("disabled")), Is.True);
        Assert.That(cut.FindAll(".dcc-wheel-reason"), Is.Empty, "a preview has nothing to explain");
        Assert.That(_control.Calls.Any(c => c.Method == "TurnTurntableAsync"), Is.False);
    }

    // ---- on the Status board

    [Test]
    public async Task The_status_board_has_a_card_per_turntable() {
        var cut = await StatusAsync();

        cut.WaitForAssertion(() => {
            var card = cut.Find("#dcc-turntables");
            Assert.That(card.QuerySelector("h2")!.TextContent.Trim(), Is.EqualTo("Turntables"));
            Assert.That(card.QuerySelectorAll(".dcc-wheel"), Has.Length.EqualTo(1));
            Assert.That(card.QuerySelector(".dcc-wheel-title")!.TextContent.Trim(), Is.EqualTo("Roundhouse turntable"));
        }, Wait);
    }

    [Test]
    public async Task A_removed_turntable_leaves_the_board() {
        var cut = await StatusAsync();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#dcc-turntables"), Has.Count.EqualTo(1)), Wait);

        var state = Demo();
        _control.State = state with { Config = state.Config with { Turntables = [] }, Turntables = [] };
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { "turntables" }, []));

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#dcc-turntables"), Is.Empty), Wait);
    }

    // ---- helpers

    // ---- R8: steps round the circle

    [Test]
    public async Task Every_step_has_a_tick_and_steps_without_track_are_grey() {
        var tt = Tt with { Steps = 18, Bays = Tt.Bays.Take(6).ToList() };
        _control.State = Demo(tt: tt);
        var cut = await WheelAsync(tt);

        Assert.That(cut.FindAll(".dcc-wheel-tick"), Has.Count.EqualTo(18));
        Assert.That(cut.FindAll(".dcc-wheel-tick--none"), Has.Count.EqualTo(12));
    }

    [TestCase(true, 2)]
    [TestCase(false, 1)]
    public async Task Both_ends_draw_a_far_end(bool both, int ends) {
        var tt = Tt with { BothEnds = both };
        _control.State = Demo(tt: tt);
        var cut = await WheelAsync(tt);

        Assert.That(cut.FindAll(".dcc-wheel-bridge-end"), Has.Count.EqualTo(ends));
    }

    [Test]
    public async Task A_bay_sits_at_its_steps_angle() {
        var tt = Tt with { Steps = 18, Bays = [new TurntableBay(4) { Address = 1 }] };
        _control.State = Demo(tt: tt);
        var cut = await WheelAsync(tt);

        var (x, y) = Centre(Bay(cut, 4));
        Assert.That((Math.Round(x, 1), Math.Round(y, 1)), Is.EqualTo((87.3, 28.4)), "60°: 138 from the centre of 320, up and to the right");
    }

    [Test]
    public async Task Clicking_a_step_in_the_editor_toggles_its_track() {
        var clicked = new List<int>();
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        var cut = _ctx.Render<TurntableWheel>(p => {
            p.Add(c => c.Turntable, Tt with { Steps = 10, Bays = Tt.Bays.Take(3).ToList() });
            p.Add(c => c.Interactive, false);
            p.Add(c => c.StepClicked, (int step) => clicked.Add(step));
            p.AddCascadingValue(_session!.State!);
        });

        var steps = cut.FindAll(".dcc-wheel-bay");
        Assert.That(steps, Has.Count.EqualTo(10), "every step can be clicked while editing");
        var eight = steps.Single(b => b.GetAttribute("data-step") == "8");
        Assert.That((eight.HasAttribute("disabled"), eight.ClassList.Contains("dcc-wheel-bay--none"), eight.GetAttribute("aria-label")),
            Is.EqualTo((false, true, "Step 8: add a track")));
        Assert.That(steps.Single(b => b.GetAttribute("data-step") == "3").GetAttribute("aria-label"), Is.EqualTo("Step 3, Roundhouse 3: remove its track"));
        await cut.InvokeAsync(() => eight.Click());
        Assert.That(clicked, Is.EqualTo(new[] { 8 }));
    }

    [Test] // R8 final review I2: the step the bridge is at was dark blue on the accent (2:1)
    public void The_step_it_is_at_is_white_on_the_accent() {
        var css = File.ReadAllText(Path.Combine(Repo.Root, "src", "DCCRailway.Web", "wwwroot", "css", "dcc.css"));
        var rule = System.Text.RegularExpressions.Regex.Match(css, @"\.dcc-wheel-bay--at \{[^}]*\}").Value;
        Assert.That(rule, Does.Contain("color: var(--dcc-accent-ink)"));
    }

    private static string Words<T>(IRenderedComponent<T> cut) where T : Microsoft.AspNetCore.Components.IComponent => cut.Find(".dcc-wheel-words").TextContent.Trim();

    private static IElement Bay<T>(IRenderedComponent<T> cut, int number) where T : Microsoft.AspNetCore.Components.IComponent =>
        cut.FindAll(".dcc-wheel-bay").Single(b => b.GetAttribute("data-bay") == number.ToString(CultureInfo.InvariantCulture));

    /// <summary>A bay's centre, in percent of the wheel's width (x) and height (y), from its style.</summary>
    private static (double X, double Y) Centre(IElement bay) {
        var style = bay.GetAttribute("style") ?? "";
        double Read(string name) {
            var start = style.IndexOf(name + ":", StringComparison.Ordinal) + name.Length + 1;
            var end = style.IndexOf('%', start);
            return double.Parse(style[start..end], CultureInfo.InvariantCulture);
        }
        return (Read("left"), Read("top"));
    }

    /// <summary>A bay's width, in percent of the wheel: its <c>--dcc-bay-size</c>, at most a 44 px button on a 320 px wheel.</summary>
    private static double Size(IElement bay) {
        var style = bay.GetAttribute("style") ?? "";
        var start = style.IndexOf("--dcc-bay-size:", StringComparison.Ordinal) + "--dcc-bay-size:".Length;
        var size = double.Parse(style[start..style.IndexOf('%', start)], CultureInfo.InvariantCulture);
        return Math.Min(size, 44 / 3.2);
    }

    private async Task<IRenderedComponent<TurntableWheel>> WheelAsync(TurntableConfig? tt = null, bool interactive = true) {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        return _ctx.Render<TurntableWheel>(p => {
            p.Add(c => c.Turntable, tt ?? Tt);
            p.Add(c => c.Interactive, interactive);
            p.AddCascadingValue(_session!.State!);
        });
    }

    private async Task<IRenderedComponent<Status>> StatusAsync() {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        return _ctx.Render<Status>(p => p.AddCascadingValue(_session!.State!));
    }
}
