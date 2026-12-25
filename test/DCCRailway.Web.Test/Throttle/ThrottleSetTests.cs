using Bunit;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Components.Throttle;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Radzen;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;

namespace DCCRailway.Web.Test.Throttle;

/// <summary>R12: this device's throttles, stacked with dots (Run trains) or all shown (the Throttle page); added and removed.</summary>
[TestFixture]
public class ThrottleSetTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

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
        _ctx.Services.AddSingleton<IDeviceStore>(_store);
        _ctx.Services.AddSingleton<TimeProvider>(new FakeTimeProvider());
        _ctx.Services.AddSingleton<ILogger<ThrottleDriver>>(NullLogger<ThrottleDriver>.Instance);
        _control = new FakeControl(FakeControl.SnapshotOf(locos: [new LocoConfig("l1", 3, null), new LocoConfig("l2", 4, null)], defaultThrottleConnection: "sim")) {
            EchoThrottleCommands = true
        };
        _session = await Sessions.ReadyAsync(_ctx, _control);
    }

    [TearDown]
    public async Task TearDown() {
        await _ctx.DisposeAsync();
        await _session.DisposeAsync();
        await _control.DisposeAsync();
    }

    private async Task<IRenderedComponent<ThrottleSet>> RenderAsync(bool stacked, params string?[] locos) {
        if (locos.Length > 0) {
            await _store.SetAsync("dcc.throttle.list", string.Join(',', locos.Select((_, i) => $"t{i + 1}")));
            for (var i = 0; i < locos.Length; i++)
                if (locos[i] is { } loco) await _store.SetAsync($"dcc.throttle.t{i + 1}.loco", loco);
        }
        var cut = _ctx.Render<ThrottleSet>(p => p.Add(s => s.Stacked, stacked).AddCascadingValue(_session.State!));
        var count = Math.Max(1, locos.Length);
        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-throttle"), Has.Count.EqualTo(count)), Wait);
        return cut;
    }

    private int Opened() => _control.Calls.Count(c => c.Method == nameof(FakeControl.OpenThrottleAsync));

    [Test]
    public async Task Stacked_there_is_a_dot_for_each_throttle_and_the_first_is_shown() {
        var cut = await RenderAsync(true, "l1", "l2", null);
        Assert.Multiple(() => {
            Assert.That(cut.FindAll("button.dcc-throttle-dot").Select(d => d.GetAttribute("aria-label")),
                Is.EqualTo(new[] { "Throttle 1", "Throttle 2", "Throttle 3" }));
            Assert.That(cut.FindAll("button.dcc-throttle-dot").Select(d => d.GetAttribute("aria-current")), Is.EqualTo(new[] { "true", null, null }));
            Assert.That(cut.Find(".dcc-throttles").ClassList, Does.Contain("dcc-throttles--stack"));
            Assert.That(cut.FindAll(".dcc-throttles-item").Select(i => i.HasAttribute("inert")), Is.EqualTo(new[] { false, true, true }),
                "R13: out of view, out of reach: no Tab stop inside a throttle that does not show");
            Assert.That(cut.FindAll(".dcc-throttles-item[aria-hidden]"), Is.Empty);
        });
        cut.Eventually(() => Assert.That(Opened(), Is.EqualTo(3), "every throttle keeps its session, shown or not"), Wait);
    }

    [Test]
    public async Task Tapping_a_dot_shows_that_throttle() {
        var cut = await RenderAsync(true, "l1", "l2");
        Act(() => cut.FindAll("button.dcc-throttle-dot")[1].Click());
        cut.Eventually(() => Assert.Multiple(() => {
            Assert.That(cut.FindAll("button.dcc-throttle-dot").Select(d => d.GetAttribute("aria-current")), Is.EqualTo(new[] { null, "true" }));
            Assert.That(_ctx.JSInterop.Invocations.Any(i => i.Identifier == "show" && Equals(i.Arguments[1], 1)), Is.True, "scrolled to it");
        }), Wait);
    }

    [Test]
    public async Task A_swipe_reported_by_the_track_moves_the_dots() {
        var cut = await RenderAsync(true, "l1", "l2");
        await cut.InvokeAsync(() => cut.Instance.Shown(1));
        Assert.That(cut.FindAll("button.dcc-throttle-dot")[1].GetAttribute("aria-current"), Is.EqualTo("true"));
        await cut.InvokeAsync(() => cut.Instance.Shown(9));
        Assert.That(cut.FindAll("button.dcc-throttle-dot")[1].GetAttribute("aria-current"), Is.EqualTo("true"), "out of range is ignored");
    }

    [Test]
    public async Task Adding_opens_a_new_throttle_and_shows_it() {
        var cut = await RenderAsync(true, "l1");
        Act(() => cut.Find("button.dcc-throttle-add").Click());
        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-throttle"), Has.Count.EqualTo(2)), Wait);
        Assert.Multiple(() => {
            Assert.That(_store.Values["dcc.throttle.list"], Is.EqualTo("t1,t2"));
            Assert.That(cut.FindAll("button.dcc-throttle-dot")[1].GetAttribute("aria-current"), Is.EqualTo("true"));
        });
    }

    [Test]
    public async Task One_throttle_has_no_remove_and_no_dots() {
        var cut = await RenderAsync(true);
        Assert.Multiple(() => {
            Assert.That(cut.FindAll("button.dcc-throttle-remove"), Is.Empty);
            Assert.That(cut.FindAll("button.dcc-throttle-dot"), Is.Empty);
            Assert.That(cut.FindAll("button.dcc-throttle-add"), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task Removing_a_throttle_with_no_loco_needs_no_asking() {
        var cut = await RenderAsync(false, "l1", null);
        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-throttle-loco")[0].TextContent, Does.Contain("l1")), Wait);
        Act(() => cut.FindAll("button.dcc-throttle-remove")[1].Click());
        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-throttle"), Has.Count.EqualTo(1)), Wait);
        Assert.That(_store.Values["dcc.throttle.list"], Is.EqualTo("t1"));
    }

    [Test]
    public async Task Removing_a_throttle_that_drives_a_loco_asks_first_and_ends_its_session() {
        var cut = await RenderAsync(false, "l1", "l2");
        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-throttle-loco")[1].TextContent, Does.Contain("l2")), Wait);

        Act(() => cut.FindAll("button.dcc-throttle-remove")[1].Click());
        cut.Eventually(() => Assert.That(cut.Find(".dcc-confirm-question").TextContent, Is.EqualTo("Remove throttle 2?")), Wait);
        Assert.That(cut.FindAll(".dcc-throttle"), Has.Count.EqualTo(2), "not yet");
        Act(() => cut.Find("button.dcc-confirm-yes").Click());

        cut.Eventually(() => Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-throttle"), Has.Count.EqualTo(1));
            Assert.That(cut.Find(".dcc-throttle-loco").TextContent, Does.Contain("l1"));
            Assert.That(_control.Calls.Any(c => c.Method == nameof(FakeControl.EndThrottleAsync)), Is.True, "its session ended");
        }), Wait);
        Assert.That(_store.Values.ContainsKey("dcc.throttle.t2.loco"), Is.False);
    }

    [Test]
    public async Task Cancel_keeps_the_throttle() {
        var cut = await RenderAsync(false, "l1", "l2");
        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-throttle-loco")[0].TextContent, Does.Contain("l1")), Wait);
        Act(() => cut.FindAll("button.dcc-throttle-remove")[0].Click());
        cut.Eventually(() => Assert.That(cut.FindAll("button.dcc-confirm-no"), Has.Count.EqualTo(1)), Wait);
        Act(() => cut.Find("button.dcc-confirm-no").Click());
        cut.Eventually(() => Assert.That((cut.FindAll(".dcc-throttle").Count, cut.FindAll(".dcc-confirm-bar").Count), Is.EqualTo((2, 0))), Wait);
    }

    [Test]
    public async Task All_shown_there_are_no_dots_and_add_is_a_tile_after_the_throttles() {
        var cut = await RenderAsync(false, "l1", "l2", null);
        var track = cut.Find(".dcc-throttles-track");
        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-throttles").ClassList, Does.Contain("dcc-throttles--grid"));
            Assert.That(cut.FindAll("button.dcc-throttle-dot"), Is.Empty);
            Assert.That(track.LastElementChild!.ClassList, Does.Contain("dcc-throttle-add"));
            Assert.That(cut.FindAll(".dcc-throttles-item[inert]"), Is.Empty);
        });
    }

    [Test]
    public async Task At_eight_throttles_add_is_gone() {
        var cut = await RenderAsync(false, "l1", null, null, null, null, null, null, null);
        Assert.That(cut.FindAll("button.dcc-throttle-add"), Is.Empty);
    }

    [Test]
    public async Task Driving_from_the_plan_uses_the_throttle_shown() {
        var cut = await RenderAsync(true, "l1", null);
        await cut.InvokeAsync(() => cut.Instance.Shown(1));
        await cut.InvokeAsync(() => cut.Instance.DriveAsync("l2"));
        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-throttle-loco").Select(e => e.TextContent.Contains("l2")),
            Is.EqualTo(new[] { false, true })), Wait);
    }

    [Test]
    public async Task Each_throttle_names_its_session_by_its_place() {
        var cut = await RenderAsync(false, "l1", "l2");
        cut.Eventually(() => Assert.That(Opened(), Is.EqualTo(2)), Wait);
        Assert.That(_control.Calls.Where(c => c.Method == nameof(FakeControl.OpenThrottleAsync)).Select(c => c.Args[0]),
            Is.EquivalentTo(new[] { "Web throttle 1", "Web throttle 2" }));
    }

    private IEnumerable<string> Names() => _control.Calls.Where(c => c.Method == nameof(FakeControl.OpenThrottleAsync)).Select(c => (string)c.Args[0]!);

    [Test]
    public async Task Removing_a_throttle_renames_the_ones_after_it_so_no_two_share_a_name() {
        var cut = await RenderAsync(false, "l1", "l2", null);
        cut.Eventually(() => Assert.That(Opened(), Is.EqualTo(3)), Wait);
        Act(() => cut.FindAll("button.dcc-throttle-remove")[0].Click());
        cut.Eventually(() => Assert.That(cut.FindAll("button.dcc-confirm-yes"), Has.Count.EqualTo(1)), Wait);
        Act(() => cut.Find("button.dcc-confirm-yes").Click());

        cut.Eventually(() => Assert.That(Names().Skip(3), Is.EquivalentTo(new[] { "Web throttle 1", "Web throttle 2" }),
            "R13: the old 2 and 3 open as 1 and 2"), Wait);
        Act(() => cut.Find("button.dcc-throttle-add").Click());
        cut.Eventually(() => Assert.That(Names().Last(), Is.EqualTo("Web throttle 3")), Wait);
        Assert.That(_control.State.Locos.Any(l => l.Id == "l2"), Is.True);
    }

    [Test]
    public async Task A_lone_throttle_takes_its_number_when_a_second_is_added() {
        var cut = await RenderAsync(true);
        cut.Eventually(() => Assert.That(Names(), Is.EqualTo(new[] { "Web throttle" })), Wait);
        Act(() => cut.Find("button.dcc-throttle-add").Click());
        cut.Eventually(() => Assert.That(Names().Skip(1), Is.EquivalentTo(new[] { "Web throttle 1", "Web throttle 2" })), Wait);
    }

    [Test]
    public async Task Remove_asks_while_a_remembered_loco_is_still_being_taken_up() {
        await _store.SetAsync("dcc.throttle.list", "t1,t2");
        await _store.SetAsync("dcc.throttle.t2.loco", "l2");
        _control.HoldTakes = true; // the take never answers: the throttle is still taking up its loco
        var cut = _ctx.Render<ThrottleSet>(p => p.AddCascadingValue(_session.State!));
        cut.Eventually(() => Assert.That(cut.FindAll("button.dcc-throttle-remove"), Has.Count.EqualTo(2)), Wait);
        Act(() => cut.FindAll("button.dcc-throttle-remove")[1].Click());
        cut.Eventually(() => Assert.That(cut.Find(".dcc-confirm-question").TextContent, Is.EqualTo("Remove throttle 2?")), Wait);
    }

    [Test]
    public async Task The_list_follows_a_change_made_in_another_tab() {
        var cut = await RenderAsync(false, "l1");
        await _store.SetAsync("dcc.throttle.list", "t1,t2");
        await cut.InvokeAsync(() => cut.Instance.ListChangedAsync());
        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-throttle"), Has.Count.EqualTo(2)), Wait);
    }

    [Test]
    public async Task The_dots_and_add_come_after_the_throttles_in_the_page_as_on_screen() {
        var cut = await RenderAsync(true, "l1", null);
        var set = cut.Find(".dcc-throttles");
        Assert.That(set.Children.Select(c => c.ClassName), Is.EqualTo(new[] { "dcc-throttles-track", "dcc-throttles-nav" }));
    }
}
