using AngleSharp.Dom;
using Bunit;
using Bunit.TestDoubles;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Config;
using DCCRailway.Web.Components.Panels;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Radzen;
using static DCCRailway.Web.Test.Panels.PanelFixtures;

namespace DCCRailway.Web.Test.Panels;

/// <summary>The panels on Run trains: tabs, the all-panels grid, previous and next, full screen and swipe, links, the address.</summary>
[TestFixture]
public class PanelDeckTests {
    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession _session = null!;
    private FakeDeviceStore _store = null!;

    private static readonly PanelConfig Main = new("Main", 4, 3, [
        new PieceConfig("straight", 0, 0) { Block = "A" },
        new PieceConfig("link", 1, 0) { Panel = "Yard" }
    ]) { Name = "Main line", Order = 1 };
    private static readonly PanelConfig Yard = new("Yard", 4, 3, [new PieceConfig("link", 0, 0) { Panel = "Main" }]) { Order = 2 };
    private static readonly PanelConfig Loft = new("Loft", 2, 2, []);

    [SetUp]
    public async Task SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _store = new FakeDeviceStore(); // one a test: what one test remembers must not reach the next
        _ctx.Services.AddSingleton<IDeviceStore>(_store);
        _control = new FakeControl(Railway([Loft, Yard, Main]));
        _session = await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo("run");
    }

    [TearDown]
    public async Task TearDown() {
        await _session.DisposeAsync();
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    [Test]
    public void The_panel_tabs_are_a_strip_with_all_panels_last() {
        var cut = Render();
        var head = cut.Find(".dcc-card.dcc-plan .dcc-plan-head");
        Assert.Multiple(() => {
            Assert.That(head.QuerySelector(".dcc-strip-items")!.GetAttribute("aria-label"), Is.EqualTo("Panels"));
            Assert.That(Tabs(cut).Select(t => t.TextContent.Trim()), Is.EqualTo(new[] { "Main line", "Yard", "Loft", "All panels" }));
            Assert.That(cut.FindAll("button").Where(b => b.GetAttribute("aria-label") is "Previous panel" or "Next panel"), Is.Empty,
                "the strip scrolls: no previous and next");
            Assert.That(cut.Find("h1").ClassList, Does.Contain("dcc-sr"), "the page's title is its header's; this one is for screen readers");
        });
    }

    [Test]
    public void The_occupied_count_shows_only_when_a_block_is_occupied() {
        var cut = Render();
        Assert.That(cut.Find(".dcc-plan-head .dcc-plan-occupied").TextContent.Trim(), Is.EqualTo("1 occupied"));

        Tabs(cut)[1].Click();

        Assert.That(cut.FindAll(".dcc-plan-occupied"), Is.Empty, "the yard has no occupied block");
    }

    [Test]
    public async Task The_occupied_count_follows_the_blocks() {
        var cut = Render();
        Assert.That(cut.FindAll(".dcc-plan-occupied"), Has.Count.EqualTo(1));

        _control.State = _control.State with { Blocks = [.. _control.State.Blocks.Select(b => b with { Occupied = false })] };
        await _control.RaiseAsync(new BlockChanged("A", false));

        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-plan-occupied"), Is.Empty, "block A is clear now"), TimeSpan.FromSeconds(2));
    }

    [Test]
    public void Legend_hides_and_shows_the_legend_and_is_remembered_on_this_device() {
        var cut = Render();
        Assert.Multiple(() => {
            Assert.That(Button(cut, "Legend").GetAttribute("aria-pressed"), Is.EqualTo("true"));
            Assert.That(cut.FindAll(".dcc-plan-legend"), Has.Count.EqualTo(1));
        });

        Button(cut, "Legend").Click();

        cut.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(Button(cut, "Legend").GetAttribute("aria-pressed"), Is.EqualTo("false"));
            Assert.That(cut.FindAll(".dcc-plan-legend"), Is.Empty);
            Assert.That(_store.Values["dcc.plan.legend"], Is.EqualTo("hidden"));
        }), TimeSpan.FromSeconds(5));
        var again = Render();
        again.WaitForAssertion(() => Assert.That(again.FindAll(".dcc-plan-legend"), Is.Empty), TimeSpan.FromSeconds(5));
    }

    [Test]
    public void Block_names_switch_hides_the_tags_and_is_remembered() {
        var cut = Render();
        Assert.That(cut.FindAll(".dcc-panel-block-tag"), Has.Count.EqualTo(1));

        Switch(cut, "Block names").Change(false);

        cut.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-panel-block-tag"), Is.Empty);
            Assert.That(_store.Values["dcc.plan.names"], Is.EqualTo("hidden"));
        }), TimeSpan.FromSeconds(5));
        var again = Render();
        again.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(again.FindAll(".dcc-panel-block-tag"), Is.Empty);
            Assert.That(Switch(again, "Block names").HasAttribute("checked"), Is.False);
        }), TimeSpan.FromSeconds(5));
    }

    [Test]
    public void Turnout_numbers_switch_still_hides_the_markers_text() {
        _control.State = Railway([new PanelConfig("Main", 4, 3, [new PieceConfig("turnout-left", 1, 1) { Turnout = "t1" }])]);
        var cut = Render();
        Assert.That(cut.FindAll(".dcc-turnout-number text"), Has.Count.EqualTo(1));

        Switch(cut, "Turnout numbers").Change(false);

        cut.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-turnout-number"), Is.Empty, "R11: the ring goes with its number");
            Assert.That(_store.Values["dcc.plan.numbers"], Is.EqualTo("hidden"));
        }), TimeSpan.FromSeconds(5));
        var again = Render();
        again.WaitForAssertion(() => Assert.That(again.FindAll(".dcc-turnout-number text"), Is.Empty), TimeSpan.FromSeconds(5));
    }

    [Test]
    public void The_legend_key_for_a_route_follows_the_look() {
        IElement? Key(string look) {
            var cut = _ctx.Render<PanelDeck>(p => p.AddCascadingValue(_session.State!).AddCascadingValue(Styles.Default with { Id = "mine", RouteLook = look }));
            return cut.FindAll(".dcc-plan-key").FirstOrDefault(k => k.TextContent.Trim() == "Route set");
        }
        Assert.Multiple(() => {
            Assert.That(Key(Styles.Band)!.QuerySelector("path")!.GetAttribute("stroke"), Is.EqualTo("var(--dcc-accent)"));
            Assert.That(Key(Styles.Band)!.QuerySelector("path")!.GetAttribute("opacity"), Is.EqualTo("0.22"));
            Assert.That(Key(Styles.Line)!.QuerySelector("path")!.GetAttribute("stroke"), Is.EqualTo("var(--dcc-accent-edge)"));
            Assert.That(Key(Styles.None), Is.Null, "no key for a look that is not shown");
        });
    }

    [Test]
    public void The_legend_has_the_six_keys_in_order() {
        var legend = Render().Find(".dcc-plan-legend");
        var keys = legend.QuerySelectorAll(".dcc-plan-key");
        Assert.Multiple(() => {
            Assert.That(keys.Select(k => k.TextContent.Trim()), Is.EqualTo(new[] { "Occupied", "Route set", "Not set", "End of track", "Other panel", "Hidden" }));
            Assert.That(keys.Select(k => (k.QuerySelector("svg")!.GetAttribute("width"), k.QuerySelector("svg")!.GetAttribute("height"))),
                Is.All.EqualTo(("22", "10")));
            Assert.That(legend.QuerySelectorAll("label.dcc-toggle").Select(l => l.TextContent.Trim()), Is.EqualTo(new[] { "Turnout numbers", "Block names" }));
        });
    }

    [Test]
    public void Tabs_follow_order_then_id_and_the_first_is_shown() {
        var cut = Render();

        Assert.Multiple(() => {
            Assert.That(Tabs(cut).Select(t => t.TextContent.Trim()), Is.EqualTo(new[] { "Main line", "Yard", "Loft", "All panels" }));
            Assert.That(Tabs(cut)[0].GetAttribute("aria-pressed"), Is.EqualTo("true"));
            Assert.That(Tabs(cut)[1].GetAttribute("aria-pressed"), Is.EqualTo("false"));
            Assert.That(Shown(cut), Is.EqualTo("Panel Main line"));
        });
    }

    [Test]
    public void A_tab_writes_the_panel_into_the_address() {
        var cut = Render();

        Tabs(cut)[1].Click();

        Assert.Multiple(() => {
            Assert.That(Nav.Uri, Is.EqualTo(Nav.BaseUri + "run?panel=Yard"));
            Assert.That(Nav.History.First().Options.ReplaceHistoryEntry, Is.False, "back returns to the panel before");
            Assert.That(Shown(cut), Is.EqualTo("Panel Yard"));
            Assert.That(Tabs(cut)[1].GetAttribute("aria-pressed"), Is.EqualTo("true"));
        });
    }

    [Test]
    public void The_address_chooses_the_panel() {
        Nav.NavigateTo("run?panel=Loft");
        var cut = Render();

        Assert.That(Shown(cut), Is.EqualTo("Panel Loft"));

        Nav.NavigateTo("run?panel=Yard"); // the browser's back button
        cut.WaitForAssertion(() => Assert.That(Shown(cut), Is.EqualTo("Panel Yard")));
    }

    [Test]
    public void An_unknown_panel_in_the_address_shows_the_first() {
        Nav.NavigateTo("run?panel=Gone");
        var cut = Render();

        Assert.That(Shown(cut), Is.EqualTo("Panel Main line"));
    }

    [Test]
    public void All_panels_shows_a_grid_of_small_drawings_that_open_a_panel() {
        var cut = Render();

        Tabs(cut)[^1].Click();

        Assert.Multiple(() => {
            Assert.That(Nav.Uri, Is.EqualTo(Nav.BaseUri + "run?panel=all"));
            Assert.That(Tabs(cut)[^1].GetAttribute("aria-pressed"), Is.EqualTo("true"));
            var thumbs = cut.FindAll(".dcc-panel-thumb");
            Assert.That(thumbs.Select(t => t.GetAttribute("aria-label")), Is.EqualTo(new[] { "Open panel Main line", "Open panel Yard", "Open panel Loft" }));
            Assert.That(cut.FindAll(".dcc-panel-thumb [inert]"), Has.Count.EqualTo(3), "a drawing in the grid is not a control");
            Assert.That(cut.FindAll(".dcc-panel-thumb svg.dcc-panel--fit"), Has.Count.EqualTo(3));
            Assert.That(cut.FindAll(".dcc-panel-thumb svg[style]"), Is.Empty, "a drawing in the grid shrinks to its box");
        });

        cut.FindAll(".dcc-panel-thumb")[1].Click();
        Assert.That(Shown(cut), Is.EqualTo("Panel Yard"));
    }

    [Test]
    public void A_link_on_a_panel_opens_that_panel() {
        var cut = Render();

        cut.Find("[aria-label='Go to panel Yard']").Click();

        Assert.Multiple(() => {
            Assert.That(Shown(cut), Is.EqualTo("Panel Yard"));
            Assert.That(Nav.Uri, Is.EqualTo(Nav.BaseUri + "run?panel=Yard"));
        });
    }

    [Test]
    public void A_panel_has_an_edit_link_back_to_itself() {
        var cut = Render();

        Assert.That(cut.Find("a.dcc-deck-edit").GetAttribute("href"), Is.EqualTo("panels/Main?return=%2Frun%3Fpanel%3DMain"));
        Button(cut, "All panels").Click();
        Assert.That(cut.FindAll("a.dcc-deck-edit"), Is.Empty, "the grid of all panels has no one panel to edit");
        Button(cut, "Open panel Yard").Click();
        Button(cut, "Full screen").Click();
        Assert.That(cut.FindAll("a.dcc-deck-edit"), Is.Empty, "not in full screen");
    }

    [Test]
    public void Full_screen_fits_the_panel_and_escape_leaves() {
        var cut = Render();

        Button(cut, "Full screen").Click();
        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-deck").ClassList, Does.Contain("dcc-deck--full"));
            Assert.That(cut.Find("svg.dcc-panel").ClassList, Does.Contain("dcc-panel--fitall"), "the whole panel, as the zoom bar says");
            Assert.That(cut.FindAll("button").Any(b => b.GetAttribute("aria-label") == "Leave full screen"));
        });

        cut.Find(".dcc-deck").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        Assert.That(cut.Find(".dcc-deck").ClassList, Does.Not.Contain("dcc-deck--full"));

        Button(cut, "Full screen").Click();
        Button(cut, "Leave full screen").Click();
        Assert.That(cut.Find(".dcc-deck").ClassList, Does.Not.Contain("dcc-deck--full"));
    }

    [Test]
    public void A_swipe_in_full_screen_moves_to_the_next_panel() {
        var cut = Render();
        Swipe(cut, 300, 200); // right: nothing, not full screen
        Assert.That(Shown(cut), Is.EqualTo("Panel Main line"));

        Button(cut, "Full screen").Click();
        Swipe(cut, 300, 200);   // a leftward swipe: next
        Assert.That(Shown(cut), Is.EqualTo("Panel Yard"));
        Swipe(cut, 200, 300);   // rightward: previous
        Assert.That(Shown(cut), Is.EqualTo("Panel Main line"));
        Swipe(cut, 300, 260);   // 40 px: too short
        Assert.That(Shown(cut), Is.EqualTo("Panel Main line"));
        Swipe(cut, 300, 200, dy: 90); // more up than across: a scroll, not a swipe
        Assert.That(Shown(cut), Is.EqualTo("Panel Main line"));
    }

    [Test]
    public void No_panels_shows_the_throttles_and_says_how_to_get_panels() {
        _control.State = Railway([]);
        var cut = Render();

        var none = cut.Find(".dcc-panel-none");
        Assert.Multiple(() => {
            Assert.That(none.TextContent.Trim(), Is.EqualTo("This layout has no panels yet. Import a DCCPanelController file under Settings, Import a file."));
            Assert.That(none.QuerySelector("a")!.GetAttribute("href"), Is.EqualTo("settings/import"));
            Assert.That(none.QuerySelector("a")!.TextContent, Is.EqualTo("Import a file"));
            Assert.That(cut.FindAll("svg"), Is.Empty);
            Assert.That(cut.FindAll("button"), Is.Empty);
        });
    }

    // 0 straight, 1 left turnout t1 (through east, diverging north-east), 2 straight, 3 corner up the diverging leg, 4 straight.
    private static readonly PanelConfig Junction = new("Main", 5, 3, [
        new PieceConfig("straight", 0, 1), new PieceConfig("turnout-left", 1, 1) { Turnout = "t1" }, new PieceConfig("straight", 2, 1),
        new PieceConfig("corner", 2, 0) { Rotation = 180 }, new PieceConfig("straight", 3, 0)]);

    private static string Words(IRenderedComponent<PanelDeck> cut) => cut.Find(".dcc-path-words").TextContent.Trim();

    [Test]
    public void Tapping_track_shows_its_path_and_says_where_it_goes() {
        _control.State = Railway([Junction]); // no blocks, no tags
        var cut = Render();

        cut.Find("[data-piece='0']").Click();

        Assert.Multiple(() => {
            Assert.That(Words(cut), Is.EqualTo("One way, it runs to the end of the drawn track. The other way, it runs to the end of the drawn track."));
            Assert.That(cut.FindAll(".dcc-panel-trace[data-trace='2']"), Is.Not.Empty, "t1 is closed: the path runs on east");
            Assert.That(cut.FindAll(".dcc-panel-trace[data-trace='4']"), Is.Empty);
            Assert.That(cut.Find("[data-piece='1']").GetAttribute("role"), Is.EqualTo("button"), "the turnout still throws");
        });
    }

    [Test]
    public async Task Throwing_a_turnout_moves_the_path() {
        _control.State = Railway([Junction]);
        var cut = Render();
        cut.Find("[data-piece='0']").Click();

        _control.State = _control.State with { Turnouts = [_control.State.Turnouts[0] with { Position = DCCRailway.Common.Types.DCCTurnoutState.Thrown }, _control.State.Turnouts[1]] };
        await _control.RaiseAsync(new TurnoutPositionChanged("t1", DCCRailway.Common.Types.DCCTurnoutState.Thrown, TurnoutSource.Command));

        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-panel-trace[data-trace='4']"), Is.Not.Empty), TimeSpan.FromSeconds(5));
    }

    [Test]
    public void Tapping_the_same_track_again_clears_the_path() {
        _control.State = Railway([Junction]);
        var cut = Render();
        cut.Find("[data-piece='0']").Click();
        cut.Find("[data-piece='0']").Click();
        Assert.That((cut.FindAll(".dcc-path-words").Count, cut.FindAll(".dcc-panel-trace").Count), Is.EqualTo((0, 0)));
    }

    [Test]
    public void Clear_hides_the_path() {
        _control.State = Railway([Junction]);
        var cut = Render();
        cut.Find("[data-piece='0']").Click();
        Button(cut, "Clear").Click();
        Assert.That(cut.FindAll(".dcc-panel-trace"), Is.Empty);
    }

    [Test]
    public void Track_in_a_block_offers_to_tag_a_train() {
        var cut = Render();

        cut.Find("[aria-label^='Block A']").Click();
        Assert.That(cut.FindAll(".dcc-tag-form"), Is.Empty, "a tap shows the path first");
        Button(cut, "Tag a train in block A").Click();

        Assert.That(cut.Find(".dcc-tag-form h3").TextContent, Is.EqualTo("Block A"));
        Button(cut, "Close").Click();
        Assert.That(cut.FindAll(".dcc-tag-form"), Is.Empty);
    }

    private BunitNavigationManager Nav => (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();

    [Test] // 2026-12-26: a panel fits to start with; the zoom bar makes it larger, smaller or as wide as the page, kept for that panel
    public void The_zoom_bar_sizes_the_panel_and_this_device_keeps_it_for_that_panel() {
        var cut = Render();
        Assert.Multiple(() => {
            Assert.That(cut.Find("svg.dcc-panel").ClassList, Does.Contain("dcc-panel--fitall"));
            Assert.That(Button(cut, "Fit").GetAttribute("aria-pressed"), Is.EqualTo("true"));
        });

        Button(cut, "Width").Click();
        Assert.That(cut.Find("svg.dcc-panel").GetAttribute("style"), Is.EqualTo("width: 100%; max-width: none"));

        Button(cut, "Larger").Click();
        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-zoom-now").TextContent.Trim(), Is.EqualTo("125%"), "measured at 100% here: the next step");
            Assert.That(cut.Find("svg.dcc-panel").GetAttribute("style"), Does.StartWith("width: ").And.EndWith("px; max-width: none"));
            Assert.That(_store.Values[PanelDeck.ZoomKey], Is.EqualTo("{\"Main\":\"125\"}"));
        });

        Button(cut, "Yard").Click();
        Assert.That(Button(cut, "Fit").GetAttribute("aria-pressed"), Is.EqualTo("true"), "another panel: its own size");
    }

    [Test]
    public async Task A_kept_size_is_used_when_the_page_opens() {
        await _store.SetAsync(PanelDeck.ZoomKey, "{\"Main\":\"50\"}");

        var cut = Render();

        Assert.That(cut.Find(".dcc-zoom-now").TextContent.Trim(), Is.EqualTo("50%"));
    }

    private IRenderedComponent<PanelDeck> Render() => _ctx.Render<PanelDeck>(p => p.AddCascadingValue(_session.State!));

    private static IReadOnlyList<IElement> Tabs(IRenderedComponent<PanelDeck> cut) => cut.FindAll(".dcc-plan-head .dcc-strip-items button");

    private static IElement Switch(IRenderedComponent<PanelDeck> cut, string label) =>
        cut.FindAll("label.dcc-toggle").Single(l => l.TextContent.Trim() == label).QuerySelector("input")!;

    private static string? Shown(IRenderedComponent<PanelDeck> cut) => cut.Find(".dcc-panel-box svg.dcc-panel").GetAttribute("aria-label");

    private static IElement Button(IRenderedComponent<PanelDeck> cut, string text) =>
        cut.FindAll("button").Single(b => b.TextContent.Trim() == text || b.GetAttribute("aria-label") == text);

    private static void Swipe(IRenderedComponent<PanelDeck> cut, double fromX, double toX, double dy = 0) {
        var box = cut.Find(".dcc-panel-box");
        box.TouchStart(new TouchEventArgs { ChangedTouches = [new TouchPoint { ClientX = fromX, ClientY = 100 }] });
        cut.Find(".dcc-panel-box").TouchEnd(new TouchEventArgs { ChangedTouches = [new TouchPoint { ClientX = toX, ClientY = 100 + dy }] });
    }
}
