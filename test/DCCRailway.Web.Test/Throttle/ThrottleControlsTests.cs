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
    public void Function_buttons_show_label_icon_and_state_in_words() {
        var cut = Buttons([new LocoFunction(0, "Headlight") { Icon = "light" }, new LocoFunction(1, "Bell"), new LocoFunction(2, "Horn", true) { Icon = "horn" }],
            new Dictionary<int, bool> { [0] = true, [1] = false });

        var buttons = cut.FindAll("button.dcc-fn");
        Assert.Multiple(() => {
            Assert.That(buttons.Select(b => b.QuerySelector(".dcc-fn-label")!.TextContent.Trim()), Is.EqualTo(new[] { "Headlight", "Bell", "Horn" }));
            Assert.That(buttons.Select(b => b.QuerySelector(".dcc-fn-state")!.TextContent.Trim()), Is.EqualTo(new[] { "on", "off", "not known" }));
            Assert.That(buttons.Select(b => b.GetAttribute("aria-pressed")), Is.EqualTo(new[] { "true", "false", null }));
            Assert.That(buttons[2].QuerySelector(".rzi")!.TextContent.Trim(), Is.EqualTo("campaign"));
            Assert.That(buttons[1].QuerySelector(".rzi"), Is.Null, "no icon: words only");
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
}
