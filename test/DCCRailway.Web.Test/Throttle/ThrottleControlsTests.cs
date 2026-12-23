using System.Text.RegularExpressions;
using Bunit;
using DCCRailway.Service.Config;
using DCCRailway.Web.Components.Throttle;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Radzen;

namespace DCCRailway.Web.Test.Throttle;

/// <summary>The speed lever (follows the finger, then the server) and the function buttons.</summary>
[TestFixture]
public class ThrottleControlsTests {
    private BunitContext _ctx = null!;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        // One fixture instance serves every test: start each afresh.
        _released.Clear();
        _failed.Clear();
        _set.Clear();
        _release = new TaskCompletionSource();
    }

    [TearDown]
    public async Task TearDown() => await _ctx.DisposeAsync();

    // ---- the lever

    private readonly List<int> _released = [];
    private readonly List<Exception> _failed = [];
    private TaskCompletionSource _release = new();

    private IRenderedComponent<SpeedLever> Lever(int? value, bool enabled = true) => _ctx.Render<SpeedLever>(p => p
        .Add(c => c.Value, value).Add(c => c.Max, 126).Add(c => c.Enabled, enabled).Add(c => c.Label, "Speed")
        .Add(c => c.Words, v => $"speed {v} of 126")
        .Add(c => c.Released, v => {
            _released.Add(v);
            return _release.Task;
        })
        .Add(c => c.Failed, EventCallback.Factory.Create<Exception>(this, e => _failed.Add(e))));

    private static string Words(IRenderedComponent<SpeedLever> cut) => cut.Find(".dcc-lever-words").TextContent.Trim();

    private static string Input(IRenderedComponent<SpeedLever> cut) => cut.Find("input.dcc-lever").GetAttribute("value")!;

    [Test]
    public void The_lever_shows_the_reported_value_in_words() {
        var cut = Lever(40);
        Assert.That((Words(cut), Input(cut), cut.Find("input.dcc-lever").GetAttribute("aria-valuetext")), Is.EqualTo(("speed 40 of 126", "40", "speed 40 of 126")));
        Assert.That(cut.Find("input.dcc-lever").GetAttribute("max"), Is.EqualTo("126"));
        Assert.That(cut.Find("input.dcc-lever").GetAttribute("aria-label"), Is.EqualTo("Speed"));
    }

    [Test]
    public void While_the_finger_is_down_the_lever_ignores_incoming_values() {
        var cut = Lever(10);
        cut.Find("input.dcc-lever").Input("30");

        cut.Render(p => p.Add(c => c.Value, 55));

        Assert.That((Input(cut), Words(cut)), Is.EqualTo(("30", "speed 30 of 126")));
        Assert.That(_released, Is.Empty);
    }

    [Test]
    public void On_release_it_sends_the_value_shows_changing_then_follows_the_server() {
        var cut = Lever(10);
        cut.Find("input.dcc-lever").Input("30");
        cut.Find("input.dcc-lever").Change("30");

        Assert.That(_released, Is.EqualTo(new[] { 30 }));
        cut.Render(p => p.Add(c => c.Value, 10)); // an older report arrives meanwhile
        Assert.That((Input(cut), Words(cut)), Is.EqualTo(("30", "speed 30 of 126, changing")));

        cut.Render(p => p.Add(c => c.Value, 30));
        _release.SetResult();
        cut.WaitForAssertion(() => Assert.That(Words(cut), Is.EqualTo("speed 30 of 126")));
        cut.Render(p => p.Add(c => c.Value, 45));
        Assert.That(Input(cut), Is.EqualTo("45"), "following the server again");
    }

    [Test]
    public void A_failed_release_follows_the_server_at_once_and_says_so() {
        var cut = Lever(10);
        cut.Find("input.dcc-lever").Change("30");

        _release.SetException(new InvalidOperationException("server unavailable"));

        cut.WaitForAssertion(() => Assert.That((Input(cut), Words(cut)), Is.EqualTo(("10", "speed 10 of 126"))));
        Assert.That(_failed.Single().Message, Is.EqualTo("server unavailable"));
    }

    [Test]
    public void A_value_not_known_says_so_and_can_still_be_driven() {
        var unknown = Lever(null); // a loco nobody has driven since the server started
        Assert.That(unknown.Find("input.dcc-lever").HasAttribute("disabled"), Is.False);
        Assert.That(Words(unknown), Is.EqualTo("Speed not known"));
        Assert.That(unknown.Find("input.dcc-lever").GetAttribute("aria-valuetext"), Is.EqualTo("Speed not known"));

        unknown.Find("input.dcc-lever").Change("20");

        Assert.That(_released, Is.EqualTo(new[] { 20 }));
    }

    [Test]
    public void No_link_disables_the_lever_and_a_change_sends_nothing() {
        var off = Lever(40, enabled: false);
        Assert.That(off.Find("input.dcc-lever").HasAttribute("disabled"), Is.True);
        Assert.That(Words(off), Is.EqualTo("Speed not known"), "no link: what the server last said may no longer hold");
        off.Find("input.dcc-lever").Change("20");

        Assert.That(_released, Is.Empty);
    }

    [Test]
    public void A_lever_that_was_being_dragged_when_the_link_went_follows_the_server_when_it_is_back() {
        var cut = Lever(10);
        cut.Find("input.dcc-lever").Input("30");
        cut.Render(p => p.Add(c => c.Enabled, false));
        cut.Find("input.dcc-lever").Change("30");
        Assert.That(_released, Is.Empty, "a release while the link is down sends nothing");

        cut.Render(p => p.Add(c => c.Enabled, true).Add(c => c.Value, 12));

        Assert.That((Input(cut), Words(cut)), Is.EqualTo(("12", "speed 12 of 126")));
    }

    // ---- function buttons

    private readonly List<(int, bool)> _set = [];

    private IRenderedComponent<FunctionButtons> Buttons(IReadOnlyList<LocoFunction> functions, IReadOnlyDictionary<int, bool>? states) =>
        _ctx.Render<FunctionButtons>(p => p.Add(c => c.Functions, functions).Add(c => c.States, states).Add(c => c.Enabled, true)
            .Add(c => c.Set, (n, on) => {
                _set.Add((n, on));
                return Task.CompletedTask;
            }));

    [Test]
    public void Function_buttons_show_number_label_and_state_in_words() {
        var cut = Buttons([new LocoFunction(0, "Headlight") { Icon = "light" }, new LocoFunction(1, "Bell"), new LocoFunction(2, "Horn", true) { Icon = "horn" }],
            new Dictionary<int, bool> { [0] = true, [1] = false });

        var buttons = cut.FindAll("button.dcc-fn");
        Assert.Multiple(() => {
            Assert.That(buttons.Select(b => b.QuerySelector(".dcc-fn-label")!.TextContent.Trim()), Is.EqualTo(new[] { "Headlight", "Bell", "Horn" }));
            Assert.That(buttons.Select(b => b.QuerySelector(".dcc-fn-state")!.TextContent.Trim()), Is.EqualTo(new[] { "on", "off", "hold" }), "a hold key says hold, not its state");
            Assert.That(buttons.Select(b => b.GetAttribute("aria-pressed")), Is.EqualTo(new[] { "true", "false", null }));
            Assert.That(buttons.Select(b => b.QuerySelector(".dcc-fn-num")!.TextContent.Trim()), Is.EqualTo(new[] { "F0", "F1", "F2" }));
            Assert.That(buttons.Select(b => b.GetAttribute("title")), Is.EqualTo(new[] { "F0 Headlight", "F1 Bell", "F2 Horn" }), "the full name on hover");
        });
        var none = Buttons([new LocoFunction(0, "F0")], null);
        Assert.That(none.Find(".dcc-fn-state").TextContent.Trim(), Is.EqualTo("not known"));
    }

    [Test]
    public void A_latching_button_sends_the_opposite_of_the_reported_state_and_on_when_not_known() {
        var cut = Buttons([new LocoFunction(0, "Light"), new LocoFunction(1, "Bell"), new LocoFunction(3, "Smoke")], new Dictionary<int, bool> { [0] = true, [1] = false });

        for (var i = 0; i < 3; i++) cut.FindAll("button.dcc-fn")[i].Click(); // found again each time: a click re-renders

        Assert.That(_set, Is.EqualTo(new[] { (0, false), (1, true), (3, true) }));
    }

    [Test]
    public void A_momentary_button_sends_on_while_pressed_and_off_on_release() {
        var cut = Buttons([new LocoFunction(2, "Horn", true)], new Dictionary<int, bool> { [2] = false });

        cut.Find("button.dcc-fn").TriggerEvent("onpointerdown", new PointerEventArgs());
        cut.Find("button.dcc-fn").TriggerEvent("onpointerup", new PointerEventArgs());
        cut.Find("button.dcc-fn").Click(); // the click that follows a press sends nothing more

        Assert.That(_set, Is.EqualTo(new[] { (2, true), (2, false) }));
    }

    [Test]
    public void Touch_targets_are_at_least_44_px() {
        var css = File.ReadAllText(Repo.FasciaCss);
        foreach (var selector in new[] { ".dcc-fn", ".dcc-lever" }) {
            var rule = Regex.Match(css, Regex.Escape(selector) + @"\s*\{([^}]*)\}");
            Assert.That(rule.Success, Is.True, selector);
            // --dcc-touch is 2.75rem, 44 px (ThemeTests checks it); a literal size must be 44 px or more.
            var height = Regex.Match(rule.Groups[1].Value, @"min-(?:height|width):\s*(?:var\(--dcc-touch\)|(\d+)px)");
            Assert.That(height.Success && (!height.Groups[1].Success || int.Parse(height.Groups[1].Value) >= 44), Is.True, $"{selector} is at least 44 px");
        }
    }

    [Test]
    public void The_dial_draws_the_speed_as_an_arc() {
        var cut = _ctx.Render<SpeedDial>(p => p.Add(c => c.Speed, 42));
        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-dial-track").GetAttribute("stroke-dasharray"), Is.EqualTo("376.99 502.65"));
            Assert.That(cut.Find(".dcc-dial-value").GetAttribute("stroke-dasharray"), Is.EqualTo("125.66 502.65"));
            Assert.That(cut.Find(".dcc-dial-speed").TextContent.Trim(), Is.EqualTo("42"));
            Assert.That(cut.Find(".dcc-dial-direction").TextContent.Trim(), Is.EqualTo("STEP")); // R7b: beside the arc
            Assert.That(cut.Find(".dcc-dial").GetAttribute("aria-hidden"), Is.EqualTo("true"));
        });
    }

    [Test]
    public void The_dial_says_not_known() {
        var cut = _ctx.Render<SpeedDial>(p => p.Add(c => c.Speed, (int?)null));
        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-dial-speed").TextContent.Trim(), Is.EqualTo("–"));
            Assert.That(cut.Find(".dcc-dial-direction").TextContent.Trim(), Is.EqualTo("NOT KNOWN"));
            Assert.That(cut.FindAll(".dcc-dial-value"), Is.Empty, "no arc, not even the dot a round cap draws");
        });
    }

    [Test]
    public void Stop_sits_between_reverse_and_forward() {
        var sent = 0;
        var cut = _ctx.Render<Direction>(p => p.Add(c => c.ShowStop, true).Add(c => c.Enabled, true)
            .Add(c => c.Send, _ => { sent++; return Task.CompletedTask; }));
        var buttons = cut.FindAll("[role=group] button");
        Assert.Multiple(() => {
            Assert.That(buttons.Select(b => b.TextContent.Trim()), Is.EqualTo(new[] { "← Reverse", "Stop", "Forward →" })); // R7b: the prototype's arrows
            Assert.That(buttons[1].ClassList, Does.Contain("dcc-throttle-stop"));
        });
        buttons[1].Click();
        Assert.That(sent, Is.EqualTo(1));
    }

    [Test]
    public void A_toggle_key_is_lit_when_on_and_says_on_or_off() { // R7b: the prototype's key, lit when on (no lamp)
        var cut = Buttons([new LocoFunction(0, "Headlight"), new LocoFunction(1, "Cab light")], new Dictionary<int, bool> { [0] = true, [1] = false });
        var keys = cut.FindAll("button.dcc-fn");
        Assert.Multiple(() => {
            Assert.That(keys.Select(k => k.ClassList.Contains("dcc-fn--on")), Is.EqualTo(new[] { true, false }));
            Assert.That(keys.All(k => k.QuerySelector(".dcc-fn-hold") is null), Is.True);
            Assert.That(keys.Select(k => k.QuerySelector(".dcc-fn-state")!.TextContent.Trim()), Is.EqualTo(new[] { "on", "off" }));
        });
    }

    [Test]
    public void A_hold_key_says_HOLD_and_hold() { // R7b: HOLD on the key (§1c), no ring
        var key = Buttons([new LocoFunction(2, "Horn", true)], new Dictionary<int, bool> { [2] = true }).Find("button.dcc-fn");
        Assert.Multiple(() => {
            Assert.That(key.QuerySelector(".dcc-fn-hold")!.TextContent.Trim(), Is.EqualTo("HOLD"));
            Assert.That(key.ClassList.Contains("dcc-fn--on"), Is.False, "a hold key is not lit by a state left on");
            Assert.That(key.QuerySelector(".dcc-fn-state")!.TextContent.Trim(), Is.EqualTo("hold"));
        });
    }

    [Test]
    public void A_hold_key_says_sounding_while_pressed() {
        var cut = Buttons([new LocoFunction(2, "Horn", true)], new Dictionary<int, bool> { [2] = false });
        cut.Find("button.dcc-fn").TriggerEvent("onpointerdown", new PointerEventArgs());
        Assert.That(cut.Find(".dcc-fn-state").TextContent.Trim(), Is.EqualTo("sounding"));
        cut.Find("button.dcc-fn").TriggerEvent("onpointerup", new PointerEventArgs());
        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-fn-state").TextContent.Trim(), Is.EqualTo("hold"));
            Assert.That(_set, Is.EqualTo(new[] { (2, true), (2, false) }));
        });
    }

    [Test]
    public void A_hold_key_held_from_the_keyboard_sounds_until_released() {
        var cut = Buttons([new LocoFunction(2, "Horn", true)], new Dictionary<int, bool> { [2] = false });
        cut.Find("button.dcc-fn").KeyDown(new KeyboardEventArgs { Key = " " });
        cut.Find("button.dcc-fn").KeyDown(new KeyboardEventArgs { Key = " ", Repeat = true }); // a held key repeats
        Assert.That((cut.Find(".dcc-fn-state").TextContent.Trim(), _set.Count), Is.EqualTo(("sounding", 1)));
        cut.Find("button.dcc-fn").KeyUp(new KeyboardEventArgs { Key = " " });
        cut.Find("button.dcc-fn").Click(); // the click a released Space makes sends nothing more
        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-fn-state").TextContent.Trim(), Is.EqualTo("hold"));
            Assert.That(_set, Is.EqualTo(new[] { (2, true), (2, false) }));
        });
    }

    [Test]
    public void A_hold_key_clicked_with_no_press_sounds_once() { // a screen reader's activation is a click alone
        var cut = Buttons([new LocoFunction(2, "Horn", true)], new Dictionary<int, bool> { [2] = false });
        cut.Find("button.dcc-fn").Click();
        Assert.That(_set, Is.EqualTo(new[] { (2, true), (2, false) }));
    }

    [Test]
    public void A_hold_key_held_with_enter_does_not_stutter() { // a held Enter repeats keydown and click
        var cut = Buttons([new LocoFunction(2, "Horn", true)], new Dictionary<int, bool> { [2] = false });
        cut.Find("button.dcc-fn").KeyDown(new KeyboardEventArgs { Key = "Enter" });
        cut.Find("button.dcc-fn").Click();
        cut.Find("button.dcc-fn").KeyDown(new KeyboardEventArgs { Key = "Enter", Repeat = true });
        cut.Find("button.dcc-fn").Click();
        cut.Find("button.dcc-fn").Click();
        Assert.That(_set, Is.EqualTo(new[] { (2, true) }), "on once, and nothing more while held");
        cut.Find("button.dcc-fn").KeyUp(new KeyboardEventArgs { Key = "Enter" });
        Assert.That(_set, Is.EqualTo(new[] { (2, true), (2, false) }));
    }

    // ---- deferred minors of the styling step 2 review

    [Test] // a press dragged off gets no click: it must not swallow a later one (a desktop screen reader's)
    public void A_hold_key_dragged_off_lets_the_next_click_sound() {
        var cut = Buttons([new LocoFunction(2, "Horn", true)], new Dictionary<int, bool> { [2] = false });
        cut.Find("button.dcc-fn").TriggerEvent("onpointerdown", new PointerEventArgs());
        cut.Find("button.dcc-fn").TriggerEvent("onpointerleave", new PointerEventArgs());
        cut.Find("button.dcc-fn").Click();
        Assert.That(_set, Is.EqualTo(new[] { (2, true), (2, false), (2, true), (2, false) }));
    }

    [Test] // the final review: dragged off and back on, then let go on the key: the click that follows is the press's own
    public void A_hold_key_dragged_off_and_back_sounds_once_for_each_time_it_is_on() {
        var cut = Buttons([new LocoFunction(2, "Horn", true)], new Dictionary<int, bool> { [2] = false });
        cut.Find("button.dcc-fn").TriggerEvent("onpointerdown", new PointerEventArgs { Buttons = 1 });
        cut.Find("button.dcc-fn").TriggerEvent("onpointerleave", new PointerEventArgs { Buttons = 1 });
        cut.Find("button.dcc-fn").TriggerEvent("onpointerenter", new PointerEventArgs { Buttons = 1 });
        cut.Find("button.dcc-fn").TriggerEvent("onpointerup", new PointerEventArgs());
        cut.Find("button.dcc-fn").Click();
        Assert.That(_set, Is.EqualTo(new[] { (2, true), (2, false) }), "off when dragged off, and no second toot on the click");
    }

    [Test] // a touch: up, then leave, then the click that belongs to the press
    public void A_hold_key_tapped_by_touch_sounds_once() {
        var cut = Buttons([new LocoFunction(2, "Horn", true)], new Dictionary<int, bool> { [2] = false });
        cut.Find("button.dcc-fn").TriggerEvent("onpointerdown", new PointerEventArgs());
        cut.Find("button.dcc-fn").TriggerEvent("onpointerup", new PointerEventArgs());
        cut.Find("button.dcc-fn").TriggerEvent("onpointerleave", new PointerEventArgs());
        cut.Find("button.dcc-fn").Click();
        Assert.That(_set, Is.EqualTo(new[] { (2, true), (2, false) }));
    }

    [Test] // Enter clicks while held, so its press is spent then: a later click is a new one
    public void A_hold_key_held_with_enter_lets_the_next_click_sound() {
        var cut = Buttons([new LocoFunction(2, "Horn", true)], new Dictionary<int, bool> { [2] = false });
        cut.Find("button.dcc-fn").KeyDown(new KeyboardEventArgs { Key = "Enter" });
        cut.Find("button.dcc-fn").Click();
        cut.Find("button.dcc-fn").KeyUp(new KeyboardEventArgs { Key = "Enter" });
        cut.Find("button.dcc-fn").Click();
        Assert.That(_set, Is.EqualTo(new[] { (2, true), (2, false), (2, true), (2, false) }));
    }

    [Test]
    public void A_hold_key_held_from_the_keyboard_looks_pressed() {
        var cut = Buttons([new LocoFunction(2, "Horn", true)], new Dictionary<int, bool> { [2] = false });
        cut.Find("button.dcc-fn").KeyDown(new KeyboardEventArgs { Key = " " });
        Assert.That(cut.Find("button.dcc-fn").ClassList, Does.Contain("dcc-fn--sounding"));
        cut.Find("button.dcc-fn").KeyUp(new KeyboardEventArgs { Key = " " });
        Assert.That(cut.Find("button.dcc-fn").ClassList, Does.Not.Contain("dcc-fn--sounding"));
        var css = File.ReadAllText(Repo.FasciaCss);
        Assert.That(css, Does.Contain(".dcc-fn--hold:active,\n.dcc-fn--sounding {"), "drawn as a pressed key");
    }

    [Test]
    public void A_hold_key_lets_go_when_focus_leaves() { // Space held, then another window: the keyup never comes
        var cut = Buttons([new LocoFunction(2, "Horn", true)], new Dictionary<int, bool> { [2] = false });
        cut.Find("button.dcc-fn").KeyDown(new KeyboardEventArgs { Key = " " });
        cut.Find("button.dcc-fn").Blur();
        Assert.Multiple(() => {
            Assert.That(_set, Is.EqualTo(new[] { (2, true), (2, false) }));
            Assert.That(cut.Find(".dcc-fn-state").TextContent.Trim(), Is.EqualTo("hold"));
        });
    }

    [Test]
    public void The_key_state_word_is_at_least_13_px_and_not_faded() {
        var css = File.ReadAllText(Repo.FasciaCss);
        var rules = Regex.Matches(css, @"(?m)^\.dcc-fn-state\s*\{([^}]*)\}").Select(m => m.Groups[1].Value).ToList();
        var last = rules.Last(r => r.Contains("font-size"));
        Assert.Multiple(() => {
            Assert.That(int.Parse(Regex.Match(last, @"font-size:\s*(\d+)px").Groups[1].Value), Is.GreaterThanOrEqualTo(13));
            Assert.That(rules.Any(r => r.Contains("opacity")), Is.False);
        });
    }
}
