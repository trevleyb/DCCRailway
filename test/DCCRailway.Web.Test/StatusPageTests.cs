using System.Text.RegularExpressions;
using AngleSharp.Dom;
using Bunit;
using Bunit.TestDoubles;
using DCCRailway.Client;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Web.Components;
using DCCRailway.Web.Pages;
using DCCRailway.Web.Shell;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

[TestFixture]
public class StatusPageTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _ctx.Services.AddSingleton(TimeProvider.System); // the heading bar's clock
        _control = new FakeControl();
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    [Test]
    public async Task The_counts_say_the_styles_words() {
        SetTurnouts(("t1", DCCTurnoutState.Thrown), ("t2", DCCTurnoutState.Closed));
        _session = await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo("status");
        var heritage = DCCRailway.Web.State.StateWords.Of(DCCRailway.Service.Config.Styles.Find(null, "heritage"));
        var cut = _ctx.Render<Status>(p => p.AddCascadingValue(_session.State!).AddCascadingValue(heritage));
        Assert.That(cut.Find(".dcc-counts").TextContent.Trim(), Is.EqualTo("2 turnouts, 1 reverse, 0 not known"));
    }

    // ---- the prototype's board (R4a, §3)

    [Test]
    public async Task The_title_says_how_many_blocks_are_occupied_and_trains_running() {
        _control.State = Layout();
        var cut = await RenderStatusAsync();
        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-ptitle h1").TextContent, Is.EqualTo("Status"));
            Assert.That(cut.Find(".dcc-ptitle .dcc-pill--amber").TextContent.Trim(), Is.EqualTo("1 block occupied"));
            Assert.That(cut.Find(".dcc-ptitle .dcc-pill--good").TextContent.Trim(), Is.EqualTo("● 1 train running"));
        });
    }

    [Test]
    public async Task Turnouts_card_heading_counts_the_thrown_in_the_styles_word() {
        _control.State = Layout();
        _session = await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo("status");
        var heritage = DCCRailway.Web.State.StateWords.Of(DCCRailway.Service.Config.Styles.Find(null, "heritage"));
        var cut = _ctx.Render<Status>(p => p.AddCascadingValue(_session.State!).AddCascadingValue(heritage));
        Assert.Multiple(() => {
            Assert.That(Section(cut, "turnouts").QuerySelector(".dcc-section-extra")!.TextContent.Trim(), Is.EqualTo(", 1 reverse"));
            Assert.That(Section(cut, "turnouts").QuerySelector(".dcc-card-h-note")!.TextContent.Trim(), Is.EqualTo("Tap one to change it."));
            Assert.That(Section(cut, "blocks").QuerySelector(".dcc-section-extra")!.TextContent.Trim(), Is.EqualTo(", 1 occupied"));
        });
    }

    [Test] // final review of R4a: the heading's count followed only a config wake
    public async Task The_thrown_count_follows_a_turnout_thrown_after_the_page_is_drawn() {
        _control.State = Layout();
        var cut = await RenderStatusAsync();
        Assert.That(Section(cut, "turnouts").QuerySelector(".dcc-section-extra")!.TextContent.Trim(), Is.EqualTo(", 1 thrown"));

        SetTurnout("t1", DCCTurnoutState.Thrown);
        await _control.RaiseAsync(new TurnoutPositionChanged("t1", DCCTurnoutState.Thrown, TurnoutSource.Feedback));

        cut.WaitForAssertion(() => Assert.That(Section(cut, "turnouts").QuerySelector(".dcc-section-extra")!.TextContent.Trim(), Is.EqualTo(", 2 thrown")), Wait);
    }

    [Test]
    public async Task Chips_sit_in_squares_grouped_by_area() {
        _control.State = Layout();
        var cut = await RenderStatusAsync();
        var groups = Section(cut, "turnouts").QuerySelectorAll(".dcc-area-group");
        Assert.Multiple(() => {
            Assert.That(groups.Select(g => g.QuerySelector("h3")!.GetAttribute("data-count")), Is.EqualTo(new[] { "1", "2", "1" }));
            Assert.That(Section(cut, "turnouts").QuerySelectorAll("ul.dcc-squares"), Has.Length.EqualTo(3));
        });
    }

    [Test]
    public async Task Routes_trains_and_connections_are_down_the_side() {
        _control.State = Layout();
        var cut = await RenderStatusAsync();
        var side = cut.Find(".dcc-status-side");
        var main = cut.Find(".dcc-status-main");
        Assert.Multiple(() => {
            Assert.That(side.QuerySelector("section#dcc-routes"), Is.Not.Null);
            Assert.That(side.QuerySelector(".dcc-trains-moving, section#dcc-trains"), Is.Not.Null, "trains moving");
            Assert.That(side.QuerySelector("section#dcc-connections"), Is.Not.Null);
            Assert.That(main.QuerySelectorAll("section.dcc-board-section").Select(x => x.Id), Is.EqualTo(new[] { "dcc-turnouts", "dcc-blocks", "dcc-signals", "dcc-lights" }));
        });
    }

    [Test]
    public async Task Lists_every_turnout_with_counts() {
        SetTurnouts(("t1", DCCTurnoutState.Thrown), ("t2", DCCTurnoutState.Closed));
        var cut = await RenderStatusAsync();

        Assert.Multiple(() => {
            Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Status"));
            Assert.That(cut.Find(".dcc-counts").TextContent.Trim(), Is.EqualTo("2 turnouts, 1 thrown, 0 not known"));
            Assert.That(ChipNames(cut), Is.EqualTo(new[] { "Turnout t1, thrown", "Turnout t2, closed" }), "in config order");
        });
    }

    [Test]
    public async Task One_turnout_is_said_in_the_singular() {
        SetTurnouts(("t1", DCCTurnoutState.Unknown));
        var cut = await RenderStatusAsync();

        Assert.That(cut.Find(".dcc-counts").TextContent.Trim(), Is.EqualTo("1 turnout, 0 thrown, 1 not known"));
    }

    [Test]
    public async Task Says_so_when_the_layout_has_nothing_on_it() {
        SetTurnouts();
        var cut = await RenderStatusAsync();

        Assert.Multiple(() => {
            Assert.That(cut.Markup, Does.Contain("Nothing is defined on this layout yet"));
            Assert.That(cut.FindAll("h2"), Is.Empty);
            Assert.That(cut.FindAll("button"), Is.Empty);
        });
    }

    [Test]
    public async Task Counts_follow_a_turnout_change() {
        SetTurnouts(("t1", DCCTurnoutState.Closed), ("t2", DCCTurnoutState.Closed));
        var cut = await RenderStatusAsync();

        SetTurnouts(("t1", DCCTurnoutState.Closed), ("t2", DCCTurnoutState.Thrown));
        await _control.RaiseAsync(new TurnoutPositionChanged("t2", DCCTurnoutState.Thrown, TurnoutSource.Feedback));

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-counts").TextContent.Trim(), Is.EqualTo("2 turnouts, 1 thrown, 0 not known")), Wait);
    }

    [Test]
    public async Task While_the_link_is_lost_every_turnout_counts_as_not_known() {
        SetTurnouts(("t1", DCCTurnoutState.Thrown), ("t2", DCCTurnoutState.Closed));
        var cut = await RenderStatusAsync();

        await _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Disconnected, null));

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-counts").TextContent.Trim(), Is.EqualTo("2 turnouts, not known")), Wait);
    }

    [Test]
    public async Task While_the_link_is_lost_the_summary_line_says_each_kind_is_not_known() {
        _control.State = Layout();
        var cut = await RenderStatusAsync();

        await LoseTheLink();

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-counts").TextContent.Trim(),
            Is.EqualTo("4 turnouts, not known · 2 blocks, not known · 2 connections, not known")), Wait);
    }

    [Test]
    public async Task Follows_a_config_change() {
        SetTurnouts(("t1", DCCTurnoutState.Closed), ("t2", DCCTurnoutState.Closed));
        var cut = await RenderStatusAsync();

        SetTurnouts(("t1", DCCTurnoutState.Closed), ("t2", DCCTurnoutState.Closed), ("t3", DCCTurnoutState.Unknown));
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { "turnouts" }, []));

        cut.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(cut.FindAll("button.dcc-chip"), Has.Count.EqualTo(3));
            Assert.That(cut.Find(".dcc-counts").TextContent.Trim(), Is.EqualTo("3 turnouts, 0 thrown, 1 not known"));
        }), Wait);
    }

    [Test]
    public async Task After_a_restart_a_removed_turnout_is_gone() {
        SetTurnouts(("t1", DCCTurnoutState.Closed), ("t2", DCCTurnoutState.Closed));
        var cut = await RenderStatusAsync();

        SetTurnouts(("t1", DCCTurnoutState.Closed));
        await _control.RaiseAsync(new ServiceRestarted());

        cut.WaitForAssertion(() => Assert.That(ChipNames(cut), Is.EqualTo(new[] { "Turnout t1, closed" })), Wait);
    }

    [Test]
    public async Task No_snapshot_yet_shows_the_heading_and_no_list() {
        SetTurnouts(("t1", DCCTurnoutState.Closed));
        _control.SnapshotError = new InvalidOperationException(StateMirror.UnavailableText);
        var cut = await RenderStatusAsync();

        Assert.Multiple(() => {
            Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Status"));
            Assert.That(cut.FindAll("button"), Is.Empty);
            Assert.That(cut.Markup, Does.Not.Contain("Nothing is defined on this layout yet"));
        });
    }

    [Test]
    public async Task Home_goes_to_the_status_page() {
        _session = await Sessions.ReadyAsync(_ctx, _control);
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();

        _ctx.Render<Home>();

        Assert.That(nav.Uri, Is.EqualTo(nav.BaseUri + "status"));
    }

    // ---- the board: sections, areas, order

    [Test]
    public async Task Sections_come_in_order_and_grouped_kinds_are_grouped_by_area() {
        _control.State = Layout();
        var cut = await RenderStatusAsync();

        Assert.Multiple(() => {
            Assert.That(cut.FindAll("h2").Select(h => h.TextContent.Trim()),
                Is.EqualTo(new[] { "Turnouts", "Blocks", "Signals", "Lights", "Routes", "Trains moving", "Connections" }), "the main column, then the side");
            Assert.That(AreaTitles(cut, "turnouts"), Is.EqualTo(new[] { "Main line", "Yard", "No area" }), "the first spelling, No area last");
            Assert.That(ItemsIn(cut, "turnouts"),
                Is.EqualTo(new[] { "Turnout t1 Main crossover", "Turnout t2 Yard entry", "Turnout t10", "Turnout t3" }), "by area, then by id");
            Assert.That(AreaTitles(cut, "signals"), Is.EqualTo(new[] { "Main line", "No area" }));
            Assert.That(AreaTitles(cut, "connections"), Is.Empty, "connections are not grouped");
            Assert.That(ItemsIn(cut, "connections"), Is.EqualTo(new[] { "Connection sim", "Connection cab2" }));
            Assert.That(ItemsIn(cut, "trains"), Is.EqualTo(new[] { "Loco L1 Big Boy" }), "only a loco that is moving");
            Assert.That(CountOf(cut, "turnouts"), Is.EqualTo("4"));
            Assert.That(CountOf(cut, "trains"), Is.EqualTo("1"));
        });
    }

    [Test]
    public async Task The_summary_line_counts_turnouts_blocks_and_connections() {
        _control.State = Layout();
        var cut = await RenderStatusAsync();

        Assert.That(cut.Find(".dcc-counts").TextContent.Trim(),
            Is.EqualTo("4 turnouts, 1 thrown, 1 not known · 2 blocks, 1 occupied · 2 connections, all connected"));
    }

    [Test]
    public async Task The_summary_line_follows_a_turnout_event() {
        _control.State = Layout();
        var cut = await RenderStatusAsync();

        SetTurnout("t1", DCCTurnoutState.Thrown);
        await _control.RaiseAsync(new TurnoutPositionChanged("t1", DCCTurnoutState.Thrown, TurnoutSource.Feedback));

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-counts").TextContent.Trim(), Does.StartWith("4 turnouts, 2 thrown, 1 not known ·")), Wait);
    }

    [Test]
    public async Task A_kind_the_layout_does_not_have_is_left_out() {
        SetTurnouts(("t1", DCCTurnoutState.Closed));
        var cut = await RenderStatusAsync();

        Assert.That(cut.FindAll("h2").Select(h => h.TextContent.Trim()), Is.EqualTo(new[] { "Turnouts" }));
    }

    [Test]
    public async Task With_no_train_moving_the_section_says_so() {
        _control.State = Layout();
        SetLoco("L1", 0);
        var cut = await RenderStatusAsync();

        Assert.Multiple(() => {
            Assert.That(Section(cut, "trains").TextContent, Does.Contain("No trains moving"));
            Assert.That(CountOf(cut, "trains"), Is.EqualTo("0"));
        });
    }

    [Test]
    public async Task A_loco_that_starts_moving_appears_without_the_page_rendering() {
        _control.State = Layout();
        var cut = await RenderStatusAsync();
        var delivered = DeliveredAfterThePage(StateKind.Loco);
        var page = PageRenders(cut);

        SetLoco("L2", 15);
        await _control.RaiseAsync(LocoEvent(4, 15));

        Assert.That(() => delivered(), Is.EqualTo(1).After(5000, 10));
        cut.WaitForAssertion(() => Assert.That(ItemsIn(cut, "trains"), Is.EqualTo(new[] { "Loco L1 Big Boy", "Loco L2" })), Wait);
        Assert.That(PageRenders(cut), Is.EqualTo(page), "the Trains moving section renders itself, not the page");
    }

    // ---- search, area and the address

    [Test]
    public async Task Search_narrows_every_section_and_the_address_follows() {
        _control.State = Layout();
        var cut = await RenderStatusAsync();

        cut.Find("input[type=search]").Input("yard");

        Assert.Multiple(() => {
            Assert.That(ItemsIn(cut, "turnouts"), Is.EqualTo(new[] { "Turnout t2 Yard entry", "Turnout t10" }));
            Assert.That(CountOf(cut, "turnouts"), Is.EqualTo("2 of 4"));
            Assert.That(ItemsIn(cut, "routes"), Is.EqualTo(new[] { "Route r1" }));
            Assert.That(ItemsIn(cut, "lights"), Is.EqualTo(new[] { "Light lt1" }));
            Assert.That(Section(cut, "signals").TextContent, Does.Contain("Nothing here matches"), "the section stays, saying so");
            Assert.That(CountOf(cut, "signals"), Is.EqualTo("0 of 2"));
            Assert.That(cut.FindAll("h2"), Has.Count.EqualTo(7), "no section disappears");
            Assert.That(Nav.Uri, Is.EqualTo(Nav.BaseUri + "status?q=yard"));
            Assert.That(Nav.History.First().Options.ReplaceHistoryEntry, Is.True, "typing does not fill the history");
        });
    }

    [Test]
    public async Task The_area_filter_narrows_every_section_and_the_address_follows() {
        _control.State = Layout();
        var cut = await RenderStatusAsync();

        AreaButton(cut, "Main line").Click();

        Assert.Multiple(() => {
            Assert.That(AreaButton(cut, "Main line").GetAttribute("aria-pressed"), Is.EqualTo("true"));
            Assert.That(ItemsIn(cut, "turnouts"), Is.EqualTo(new[] { "Turnout t1 Main crossover" }));
            Assert.That(AreaTitles(cut, "turnouts"), Is.EqualTo(new[] { "Main line" }));
            Assert.That(ItemsIn(cut, "blocks"), Is.EqualTo(new[] { "Block b1" }));
            Assert.That(ItemsIn(cut, "connections"), Is.EqualTo(new[] { "Connection sim", "Connection cab2" }), "connections have no area: they stay");
            Assert.That(ItemsIn(cut, "trains"), Is.EqualTo(new[] { "Loco L1 Big Boy" }), "locos have no area: a running train stays");
            Assert.That(Section(cut, "lights").TextContent, Does.Contain("Nothing here matches"));
            Assert.That(Nav.Uri, Is.EqualTo(Nav.BaseUri + "status?area=Main%20line"));
        });

        AreaButton(cut, "All").Click();

        Assert.Multiple(() => {
            Assert.That(ItemsIn(cut, "turnouts"), Has.Count.EqualTo(4));
            Assert.That(Nav.Uri, Is.EqualTo(Nav.BaseUri + "status"));
        });
    }

    [Test]
    public async Task With_an_area_picked_the_search_still_narrows_connections_and_trains() {
        _control.State = Layout();
        var cut = await RenderStatusAsync("status?area=Yard");

        cut.Find("input[type=search]").Input("cab2");

        Assert.Multiple(() => {
            Assert.That(ItemsIn(cut, "connections"), Is.EqualTo(new[] { "Connection cab2" }));
            Assert.That(ItemsIn(cut, "trains"), Is.Empty);
            Assert.That(Section(cut, "trains").TextContent, Does.Contain("Nothing here matches"));
        });
    }

    [Test]
    public async Task A_keystroke_filters_the_board_once_and_a_new_address_filters_it_again() {
        _control.State = Layout();
        var cut = await RenderStatusAsync();
        var passes = cut.Instance.FilterPasses;

        cut.Find("input[type=search]").Input("yard");

        Assert.Multiple(() => {
            Assert.That(Nav.Uri, Is.EqualTo(Nav.BaseUri + "status?q=yard"));
            Assert.That(cut.Instance.FilterPasses, Is.EqualTo(passes + 1), "the address the page wrote itself is not read back and filtered again");
        });

        Nav.NavigateTo("status?q=t3"); // the browser's back button, or a link

        cut.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(ItemsIn(cut, "turnouts"), Is.EqualTo(new[] { "Turnout t3" }));
            Assert.That(cut.Instance.FilterPasses, Is.EqualTo(passes + 2));
        }), Wait);
    }

    [Test]
    public async Task A_search_filter_or_switch_change_is_announced_with_what_is_shown() {
        _control.State = Layout(); // 13 items: 2 connections, 4 turnouts, 2 routes, 2 blocks, 2 signals, 1 light
        var cut = await RenderStatusAsync();
        var region = cut.Find(".dcc-board-announce");
        Assert.Multiple(() => {
            Assert.That(region.GetAttribute("role"), Is.EqualTo("status"));
            Assert.That(region.GetAttribute("aria-live"), Is.EqualTo("polite"));
            Assert.That(region.TextContent.Trim(), Is.Empty, "nothing is said on opening");
        });

        cut.Find("input[type=search]").Input("yard");
        Assert.That(cut.Find(".dcc-board-announce").TextContent.Trim(), Is.EqualTo("5 of 13 items shown"));

        AreaButton(cut, "Main line").Click();
        Assert.That(cut.Find(".dcc-board-announce").TextContent.Trim(), Is.EqualTo("0 of 13 items shown"));

        cut.Find("input[type=search]").Input("");
        Switch(cut).Change(true);
        Assert.That(cut.Find(".dcc-board-announce").TextContent.Trim(), Is.EqualTo("0 of 13 items shown"), "nothing on the main line needs attention");

        AreaButton(cut, "All").Click();
        Assert.That(cut.Find(".dcc-board-announce").TextContent.Trim(), Is.EqualTo("2 of 13 items shown"));

        SetTurnout("t1", DCCTurnoutState.Unknown);
        await _control.RaiseAsync(new TurnoutPositionChanged("t1", DCCTurnoutState.Unknown, TurnoutSource.Feedback));
        cut.WaitForAssertion(() => Assert.That(ItemsIn(cut, "turnouts"), Has.Count.EqualTo(2)), Wait);
        Assert.That(cut.Find(".dcc-board-announce").TextContent.Trim(), Is.EqualTo("2 of 13 items shown"), "an item's own event says nothing");

        Switch(cut).Change(false);
        Assert.That(cut.Find(".dcc-board-announce").TextContent.Trim(), Is.EqualTo("All 13 items shown"));
    }

    [Test]
    public async Task The_address_sets_the_filter_search_and_switch_on_opening() {
        _control.State = Layout();
        var cut = await RenderStatusAsync("status?area=Yard&q=t&attention=1");

        Assert.Multiple(() => {
            Assert.That(AreaButton(cut, "Yard").GetAttribute("aria-pressed"), Is.EqualTo("true"));
            Assert.That(cut.Find("input[type=search]").GetAttribute("value"), Is.EqualTo("t"));
            Assert.That(Switch(cut).HasAttribute("checked"), Is.True);
            Assert.That(Section(cut, "turnouts").TextContent, Does.Contain("Nothing here matches"), "no yard turnout needs attention");
        });
    }

    // ---- only what needs attention

    [Test]
    public async Task The_switch_shows_only_what_needs_attention_and_the_address_follows() {
        _control.State = Layout();
        var cut = await RenderStatusAsync();

        Switch(cut).Change(true);

        Assert.Multiple(() => {
            Assert.That(cut.Find($"label[for='{Switch(cut).Id}']").TextContent.Trim(), Is.EqualTo("Only what needs attention"));
            Assert.That(ItemsIn(cut, "turnouts"), Is.EqualTo(new[] { "Turnout t3" }), "its position is not known");
            Assert.That(ItemsIn(cut, "signals"), Is.EqualTo(new[] { "Signal M3" }), "it is held");
            Assert.That(Section(cut, "blocks").TextContent, Does.Contain("Nothing here matches"));
            Assert.That(Nav.Uri, Is.EqualTo(Nav.BaseUri + "status?attention=1"));
        });

        Switch(cut).Change(false);

        Assert.Multiple(() => {
            Assert.That(ItemsIn(cut, "turnouts"), Has.Count.EqualTo(4));
            Assert.That(Nav.Uri, Is.EqualTo(Nav.BaseUri + "status"));
        });
    }

    [Test]
    public async Task With_the_switch_on_an_item_that_comes_to_need_attention_appears() {
        _control.State = Layout();
        var cut = await RenderStatusAsync("status?attention=1");

        SetTurnout("t1", DCCTurnoutState.Unknown);
        await _control.RaiseAsync(new TurnoutPositionChanged("t1", DCCTurnoutState.Unknown, TurnoutSource.Feedback));

        cut.WaitForAssertion(() => Assert.That(ItemsIn(cut, "turnouts"), Is.EqualTo(new[] { "Turnout t1 Main crossover", "Turnout t3" })), Wait);
    }

    [Test]
    public async Task With_the_switch_on_a_lost_link_shows_every_item_not_known_and_the_board_keeps_its_order_when_it_returns() {
        _control.State = Layout();
        var cut = await RenderStatusAsync("status?attention=1");
        var topBar = _ctx.Render<HeadingBar>(p => p.AddCascadingValue(_session!.State!)); // R10: the heading bar (TopBar is gone)
        var headings = cut.FindAll("h2").Select(h => h.TextContent.Trim()).ToList();

        await _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Disconnected, null));

        cut.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(ItemsIn(cut, "turnouts"), Has.Count.EqualTo(4));
            Assert.That(ItemsIn(cut, "routes"), Is.EqualTo(new[] { "Route r2", "Route r1" }), "a route's stale state does not hide it");
            Assert.That(ItemsIn(cut, "blocks"), Has.Count.EqualTo(2));
            Assert.That(ItemsIn(cut, "lights"), Has.Count.EqualTo(1));
            Assert.That(ItemsIn(cut, "connections"), Has.Count.EqualTo(2));
            Assert.That(cut.FindAll(".dcc-board-section .dcc-chip").Select(c => c.GetAttribute("aria-label")), Has.All.Contain("not known"));
            Assert.That(CountOf(cut, "trains"), Is.EqualTo("not known"));
            Assert.That(Section(cut, "trains").QuerySelector(".dcc-section-empty")!.TextContent.Trim(), Is.EqualTo("Not known while the link is lost."));
            Assert.That(ItemsIn(cut, "trains"), Is.Empty, "no speed is known, so no train is listed as moving");
            Assert.That(topBar.Find("button.dcc-stop-all").HasAttribute("disabled"), Is.False, "Stop all is still there to stop every train");
        }), Wait);

        await _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Connected, null));

        cut.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(ItemsIn(cut, "turnouts"), Is.EqualTo(new[] { "Turnout t3" }));
            Assert.That(cut.FindAll("h2").Select(h => h.TextContent.Trim()), Is.EqualTo(headings), "the sections keep their order");
        }), Wait);
    }

    [Test]
    public async Task After_a_failed_restart_trains_moving_is_not_known_and_lists_no_train() {
        _control.State = Layout(); // L1 moving at speed 20
        var cut = await RenderStatusAsync();
        Assert.That(ItemsIn(cut, "trains"), Is.EqualTo(new[] { "Loco L1 Big Boy" }));

        // The client's snapshot keeps the last speeds it heard (it is not stale), but no service runs: they are not known.
        await _control.RaiseAsync(new RestartRequired("the config does not load"));

        cut.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(CountOf(cut, "trains"), Is.EqualTo("not known"));
            Assert.That(Section(cut, "trains").QuerySelector(".dcc-section-empty")!.TextContent.Trim(), Is.EqualTo("Not known while the link is lost."));
            Assert.That(ItemsIn(cut, "trains"), Is.Empty);
        }), Wait);
    }

    // ---- the config changes while the board is open

    [Test]
    public async Task A_config_change_adds_renames_and_removes_without_a_reload() {
        _control.State = Layout();
        var cut = await RenderStatusAsync();

        var s = _control.State;
        _control.State = s with {
            Config = s.Config with {
                Turnouts = [
                    new TurnoutConfig("t1", "sim", 1) { Name = "Up crossover", Area = "Main line" },
                    new TurnoutConfig("t10", "sim", 10) { Area = "yard " },
                    new TurnoutConfig("t3", "sim", 3),
                    new TurnoutConfig("t4", "sim", 4) { Area = "Yard" }
                ]
            },
            Turnouts = [
                s.Turnouts.Single(t => t.Id == "t1"), s.Turnouts.Single(t => t.Id == "t10"), s.Turnouts.Single(t => t.Id == "t3"),
                new TurnoutSnapshot("t4", "sim", 4, null, DCCTurnoutState.Closed)
            ]
        };
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { "turnouts" }, []));

        cut.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(ItemsIn(cut, "turnouts"), Is.EqualTo(new[] { "Turnout t1 Up crossover", "Turnout t4", "Turnout t10", "Turnout t3" }));
            Assert.That(AreaTitles(cut, "turnouts"), Is.EqualTo(new[] { "Main line", "yard", "No area" }), "t10 is now the first yard item met");
        }), Wait);
        Assert.That(_ctx.Renderer.UnhandledException.IsCompleted, Is.False, "nothing thrown for the removed chip");
    }

    // ---- a big layout

    [Test]
    public async Task With_500_turnouts_one_event_renders_one_chip_and_not_the_page() {
        SetTurnouts(Enumerable.Range(1, 500).Select(i => ($"t{i}", DCCTurnoutState.Closed)).ToArray());
        var cut = await RenderStatusAsync();
        var chips = cut.FindComponents<TurnoutChip>();
        Assert.That(chips, Has.Count.EqualTo(500));
        var t7 = chips.Single(c => c.Instance.TurnoutId == "t7");
        var t8 = chips.Single(c => c.Instance.TurnoutId == "t8");
        var delivered = DeliveredAfterThePage(StateKind.Turnout);
        var before = chips.ToDictionary(c => c.Instance.TurnoutId, c => c.RenderCount);
        var page = PageRenders(cut);

        SetTurnout("t7", DCCTurnoutState.Thrown);
        await _control.RaiseAsync(new TurnoutPositionChanged("t7", DCCTurnoutState.Thrown, TurnoutSource.Feedback));

        Assert.That(() => delivered(), Is.EqualTo(1).After(5000, 10));
        cut.WaitForAssertion(() => Assert.That(t7.Find("button").GetAttribute("aria-label"), Is.EqualTo("Turnout t7, thrown")), Wait);
        Assert.Multiple(() => {
            Assert.That(t7.RenderCount, Is.GreaterThan(before["t7"]), "the turnout's own chip renders");
            Assert.That(t8.RenderCount, Is.EqualTo(before["t8"]), "another chip does not render");
            Assert.That(chips.Where(c => c.RenderCount != before[c.Instance.TurnoutId]).Select(c => c.Instance.TurnoutId), Is.EqualTo(new[] { "t7" }),
                "of the 500 chips, only its own renders");
            Assert.That(PageRenders(cut), Is.EqualTo(page), "the page does not render");
        });

        Switch(cut).Change(true);
        Assert.That(PageRenders(cut), Is.GreaterThan(page), "and the measure does see the page render");
    }

    // ---- reset all turnouts

    [Test]
    public async Task Reset_asks_first_naming_the_count_and_confirm_calls_it_once() {
        _control.State = Layout();
        var cut = await RenderStatusAsync();

        ResetButton(cut).Click();

        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-confirm-question").TextContent.Trim(), Is.EqualTo("Move all 4 turnouts to their start-up positions?"));
            Assert.That(cut.FindAll(".dcc-confirm-bar button").Select(b => b.TextContent.Trim()), Is.EqualTo(new[] { "Reset turnouts", "Cancel" }));
            Assert.That(_control.Calls, Is.Empty, "nothing sent before the confirm");
        });

        cut.Find(".dcc-confirm-yes").Click();

        cut.WaitForAssertion(() => Assert.That(_control.Calls.Select(c => (c.Method, c.Args)),
            Is.EqualTo(new[] { ("ResetTurnoutsAsync", new object?[] { null }) })), Wait);
        Assert.That(cut.FindAll(".dcc-confirm-bar"), Is.Empty, "the bar closes");
    }

    [Test]
    public async Task Reset_cancelled_calls_nothing_and_the_focus_returns_to_the_button() {
        _control.State = Layout();
        var cut = await RenderStatusAsync();
        // The button's reference as first rendered: bUnit writes it only when an element is new, and this one stays.
        var resetReference = ResetButton(cut).GetAttribute("blazor:elementReference");

        ResetButton(cut).Click();
        _ctx.JSInterop.VerifyFocusAsyncInvoke().Arguments[0].ShouldBeElementReferenceTo(cut.Find(".dcc-confirm-yes"));
        cut.Find(".dcc-confirm-no").Click();

        Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-confirm-bar"), Is.Empty);
            Assert.That(_control.Calls, Is.Empty);
            Assert.That(resetReference, Is.Not.Empty);
            Assert.That(((ElementReference)_ctx.JSInterop.VerifyFocusAsyncInvoke(2)[1].Arguments[0]!).Id, Is.EqualTo(resetReference),
                "the focus is back on Reset all turnouts");
        });
    }

    [Test]
    public async Task A_reset_that_fails_shows_the_servers_message() {
        _control.State = Layout();
        _control.OnCall = _ => Task.FromException(new InvalidOperationException("connection sim is not connected"));
        var cut = await RenderStatusAsync();

        ResetButton(cut).Click();
        cut.Find(".dcc-confirm-yes").Click();

        cut.WaitForAssertion(() => Assert.That(Notifications().Select(n => n.Detail), Has.Some.EqualTo("connection sim is not connected")), Wait);
    }

    [Test]
    public async Task Reset_is_disabled_while_the_link_is_lost() {
        _control.State = Layout();
        var cut = await RenderStatusAsync();
        Assert.That(ResetButton(cut).HasAttribute("disabled"), Is.False);

        await _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Disconnected, null));

        cut.WaitForAssertion(() => Assert.That(ResetButton(cut).HasAttribute("disabled"), Is.True), Wait);
    }

    // ---- review round 1

    [Test]
    public async Task With_no_train_moving_when_the_link_is_lost_the_section_says_only_not_known() {
        _control.State = Layout();
        SetLoco("L1", 0);
        var cut = await RenderStatusAsync();

        await LoseTheLink();

        cut.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(Section(cut, "trains").QuerySelector(".dcc-section-empty")!.TextContent.Trim(), Is.EqualTo("Not known while the link is lost."));
            Assert.That(ItemsIn(cut, "trains"), Is.Empty);
            Assert.That(CountOf(cut, "trains"), Is.EqualTo("not known"));
        }), Wait);
    }

    [Test]
    public async Task With_the_switch_on_a_moving_train_still_shows() {
        _control.State = Layout();
        var cut = await RenderStatusAsync("status?attention=1");

        Assert.Multiple(() => {
            Assert.That(ItemsIn(cut, "trains"), Is.EqualTo(new[] { "Loco L1 Big Boy" }));
            Assert.That(CountOf(cut, "trains"), Is.EqualTo("1"));
        });
    }

    [Test]
    public async Task An_area_named_no_area_beside_items_with_no_area_does_not_break_the_board() {
        _control.State = Layout();
        var s = _control.State;
        _control.State = s with {
            Config = s.Config with { Turnouts = s.Config.Turnouts.Select(t => t.Id == "t1" ? t with { Area = "No area" } : t).ToList() }
        };
        var cut = await RenderStatusAsync();

        cut.Find("input[type=search]").Input("t"); // a render that diffs the area groups against the last

        Assert.Multiple(() => {
            Assert.That(ItemsIn(cut, "turnouts"), Has.Count.EqualTo(4));
            Assert.That(_ctx.Renderer.UnhandledException.IsCompleted, Is.False);
        });
    }

    [Test]
    public async Task An_area_in_the_address_that_the_layout_does_not_have_is_dropped() {
        _control.State = Layout();
        var cut = await RenderStatusAsync("status?area=Nowhere");

        Assert.Multiple(() => {
            Assert.That(AreaButton(cut, "All").GetAttribute("aria-pressed"), Is.EqualTo("true"));
            Assert.That(ItemsIn(cut, "turnouts"), Has.Count.EqualTo(4));
            Assert.That(Nav.Uri, Is.EqualTo(Nav.BaseUri + "status"));
        });
    }

    [Test]
    public async Task An_area_removed_by_a_config_change_while_chosen_is_dropped() {
        _control.State = Layout();
        var cut = await RenderStatusAsync();
        AreaButton(cut, "Main line").Click();

        var s = _control.State;
        string? Moved(string? area) => area == "Main line" ? "Up side" : area;
        _control.State = s with {
            Config = s.Config with {
                Turnouts = s.Config.Turnouts.Select(t => t with { Area = Moved(t.Area) }).ToList(),
                Routes = s.Config.Routes.Select(r => r with { Area = Moved(r.Area) }).ToList(),
                Blocks = s.Config.Blocks.Select(b => b with { Area = Moved(b.Area) }).ToList(),
                Signals = s.Config.Signals.Select(m => m with { Area = Moved(m.Area) }).ToList()
            }
        };
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { "turnouts" }, []));

        cut.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(AreaButton(cut, "All").GetAttribute("aria-pressed"), Is.EqualTo("true"));
            Assert.That(ItemsIn(cut, "turnouts"), Has.Count.EqualTo(4));
            Assert.That(Nav.Uri, Is.EqualTo(Nav.BaseUri + "status"));
        }), Wait);
    }

    [Test]
    public async Task The_confirm_bar_closes_when_the_link_is_lost() {
        _control.State = Layout();
        var cut = await RenderStatusAsync();
        ResetButton(cut).Click();

        await LoseTheLink();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-confirm-bar"), Is.Empty), Wait);
    }

    [Test]
    public async Task Reset_cannot_be_asked_for_again_while_one_is_on_its_way() {
        _control.State = Layout();
        var release = new TaskCompletionSource();
        _control.OnCall = _ => release.Task;
        var cut = await RenderStatusAsync();

        ResetButton(cut).Click();
        cut.Find(".dcc-confirm-yes").Click();

        Assert.That(ResetButton(cut).GetAttribute("aria-disabled"), Is.EqualTo("true"));
        ResetButton(cut).Click();
        Assert.That(cut.FindAll(".dcc-confirm-bar"), Is.Empty, "a tap while resetting asks nothing");

        release.SetResult();
        cut.WaitForAssertion(() => Assert.That(ResetButton(cut).HasAttribute("aria-disabled"), Is.False), Wait);
        Assert.That(_control.Calls, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task A_reset_on_its_way_is_cancelled_when_the_page_goes() {
        _control.State = Layout();
        var release = new TaskCompletionSource();
        _control.OnCall = _ => release.Task;
        var cut = await RenderStatusAsync();
        ResetButton(cut).Click();
        cut.Find(".dcc-confirm-yes").Click();
        Assert.That(_control.ResetToken.IsCancellationRequested, Is.False);

        await _ctx.DisposeComponentsAsync();

        Assert.That(_control.ResetToken.IsCancellationRequested, Is.True);
        release.SetResult();
    }

    [Test]
    public async Task Attention_other_than_1_in_the_address_means_off() {
        _control.State = Layout();
        var cut = await RenderStatusAsync("status?attention=yes");

        Assert.Multiple(() => {
            Assert.That(Switch(cut).HasAttribute("checked"), Is.False);
            Assert.That(ItemsIn(cut, "turnouts"), Has.Count.EqualTo(4));
        });
    }

    [Test]
    public async Task A_search_with_an_ampersand_survives_the_address() {
        _control.State = Layout();
        var cut = await RenderStatusAsync();
        cut.Find("input[type=search]").Input("a&b");
        var address = Nav.Uri;

        // A fresh page opened at that address, as after a refresh.
        await _ctx.DisposeComponentsAsync();
        Nav.NavigateTo(address);
        var reopened = _ctx.Render<Status>(p => p.AddCascadingValue(_session!.State!));

        Assert.Multiple(() => {
            Assert.That(address, Is.EqualTo(Nav.BaseUri + "status?q=a%26b"));
            Assert.That(reopened.Find("input[type=search]").GetAttribute("value"), Is.EqualTo("a&b"));
        });
    }

    [Test]
    public async Task An_event_for_an_item_a_config_change_removed_throws_nothing() {
        _control.State = Layout();
        var cut = await RenderStatusAsync("status?attention=1");
        var s = _control.State;
        _control.State = s with {
            Config = s.Config with { Turnouts = s.Config.Turnouts.Where(t => t.Id != "t2").ToList() },
            Turnouts = s.Turnouts.Where(t => t.Id != "t2").ToList()
        };
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { "turnouts" }, []));
        var delivered = DeliveredAfterThePage(StateKind.Turnout);

        await _control.RaiseAsync(new TurnoutPositionChanged("t2", DCCTurnoutState.Closed, TurnoutSource.Feedback));

        Assert.That(() => delivered(), Is.EqualTo(1).After(5000, 10));
        Assert.Multiple(() => {
            Assert.That(ItemsIn(cut, "turnouts"), Is.EqualTo(new[] { "Turnout t3" }));
            Assert.That(_ctx.Renderer.UnhandledException.IsCompleted, Is.False);
        });
    }

    private Task LoseTheLink() =>
        _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Disconnected, null));

    // ---- helpers

    private BunitNavigationManager Nav => (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();

    /// <summary>
    /// A layout with every kind: two connections (connected, power on); L1 moving and L2 stopped; turnouts in "Main line",
    /// "Yard" (spelt "yard " once) and none, with t3's position not known; routes, blocks, signals (M3 held) and a light.
    /// </summary>
    private static RailwaySnapshot Layout() {
        var connections = new[] { new ConnectionConfig { Id = "sim", Plugin = "Simulator" }, new ConnectionConfig { Id = "cab2", Plugin = "Simulator" } };
        LocoConfig[] locos = [new LocoConfig("L1", 3, "sim") { Name = "Big Boy" }, new LocoConfig("L2", 4, "sim")];
        TurnoutConfig[] turnouts = [
            new TurnoutConfig("t1", "sim", 1) { Name = "Main crossover", Area = "Main line" },
            new TurnoutConfig("t2", "sim", 2) { Name = "Yard entry", Area = "Yard" },
            new TurnoutConfig("t10", "sim", 10) { Area = "yard " },
            new TurnoutConfig("t3", "sim", 3)
        ];
        LightConfig[] lights = [new LightConfig("lt1", "sim", 20) { Area = "Yard" }];
        BlockConfig[] blocks = [new BlockConfig("b1", []) { Area = "Main line" }, new BlockConfig("b2", []) { Area = "Yard" }];
        MastConfig[] signals = [new MastConfig("M2", "uk", []) { Area = "Main line" }, new MastConfig("M3", "uk", [])];
        RouteConfig[] routes = [new RouteConfig("r1", []) { Area = "Yard" }, new RouteConfig("r2", []) { Area = "Main line" }];
        var config = new ConfigSnapshot("test", null, RailwayConfig.DefaultRouteStepMs, connections, locos, turnouts, lights, [], blocks, [],
            signals, routes);
        return new RailwaySnapshot(config,
            connections.Select(c => new ConnectionSnapshot(c.Id, c.Plugin, ConnectionState.Connected, true, null)).ToList(),
            [new LocoSnapshot("L1", "sim", 3, 20, DCCDirection.Forward, null), new LocoSnapshot("L2", "sim", 4, 0, DCCDirection.Forward, null)],
            [
                new TurnoutSnapshot("t1", "sim", 1, null, DCCTurnoutState.Closed), new TurnoutSnapshot("t2", "sim", 2, null, DCCTurnoutState.Thrown),
                new TurnoutSnapshot("t10", "sim", 10, null, DCCTurnoutState.Closed), new TurnoutSnapshot("t3", "sim", 3, null, DCCTurnoutState.Unknown)
            ],
            [new LightSnapshot("lt1", "sim", 20, false)],
            [],
            [new BlockSnapshot("b1", [], true), new BlockSnapshot("b2", [], false)],
            [new SignalSnapshot("M2", "uk", "stop", false, true), new SignalSnapshot("M3", "uk", "stop", true, true)],
            [new RouteSnapshot("r1", null, RouteState.Inactive), new RouteSnapshot("r2", null, RouteState.Inactive)],
            1);
    }

    private void SetTurnout(string id, DCCTurnoutState position) =>
        _control.State = _control.State with { Turnouts = _control.State.Turnouts.Select(t => t.Id == id ? t with { Position = position } : t).ToList() };

    private void SetLoco(string id, int speed) =>
        _control.State = _control.State with { Locos = _control.State.Locos.Select(l => l.Id == id ? l with { Speed = speed } : l).ToList() };

    private static LocoStateChanged LocoEvent(int address, int speed) =>
        new("sim", new DCCAddress(address, DCCAddressType.Short), speed, DCCDirection.Forward, new Dictionary<int, bool>(), LocoStateSource.Commanded);

    /// <summary>Counts the wakes of a watcher of <paramref name="kind"/> added after the page's, run on the renderer's dispatcher.</summary>
    private Func<int> DeliveredAfterThePage(StateKind kind) {
        var count = 0;
        _session!.State!.Watch(kind, why => {
            if (why == Wake.Item) _ = _ctx.Renderer.Dispatcher.InvokeAsync(() => count++);
        });
        return () => count;
    }

    private void SetTurnouts(params (string Id, DCCTurnoutState Position)[] turnouts) {
        var snapshot = FakeControl.SnapshotOf(turnouts: turnouts.Select((t, i) => new TurnoutConfig(t.Id, "sim", i + 1)).ToList());
        _control.State = snapshot with {
            Turnouts = snapshot.Turnouts.Select((t, i) => t with { Position = turnouts[i].Position }).ToList()
        };
    }

    private void WithPanels(string? wholeLayout) {
        var s = FakeControl.SnapshotOf(turnouts: [new TurnoutConfig("t1", "sim", 1)]); // something on the board
        _control.State = s with { Config = s.Config with {
            Panels = [new PanelConfig("yard", 2, 1, [new PieceConfig("straight", 0, 0)]) { Name = "Yard" }],
            Display = wholeLayout is null ? null : new DisplayConfig { WholeLayout = wholeLayout }
        } };
    }

    [Test]
    public async Task Status_shows_the_whole_layout_first() {
        WithPanels("yard");

        var cut = await RenderStatusAsync();

        cut.Eventually(() => Assert.That(cut.FindAll("section.dcc-whole-layout"), Has.Count.EqualTo(1)), Wait);
        var section = cut.Find("section.dcc-whole-layout");
        Assert.Multiple(() => {
            Assert.That(section.QuerySelector("h2")!.TextContent.Trim(), Is.EqualTo("Whole layout"));
            Assert.That(section.QuerySelector("svg.dcc-panel")!.GetAttribute("aria-label"), Is.EqualTo("Panel Yard"));
            Assert.That(section.QuerySelector("svg.dcc-panel")!.ClassList, Does.Contain("dcc-panel--fitall"), "fitted to the page");
            Assert.That(section.QuerySelector("a")!.GetAttribute("href"), Is.EqualTo("run?panel=yard"));
            Assert.That(section.QuerySelector("a")!.TextContent.Trim(), Is.EqualTo("Open on Run trains"));
            Assert.That(cut.Markup.IndexOf("dcc-whole-layout", StringComparison.Ordinal),
                Is.LessThan(cut.Markup.IndexOf("dcc-board-controls", StringComparison.Ordinal)), "above the board");
        });
    }

    [TestCase(null)]
    [TestCase("gone")]
    public async Task Status_without_a_whole_layout_shows_no_drawing(string? wholeLayout) {
        WithPanels(wholeLayout);

        var cut = await RenderStatusAsync();

        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-board-controls"), Is.Not.Empty), Wait);
        Assert.That(cut.FindAll("section.dcc-whole-layout"), Is.Empty);
    }

    /// <summary>Renders the page at <paramref name="address"/> (relative to the base), as the router would.</summary>
    [Test]
    public async Task Reset_all_turnouts_is_a_small_button() {
        _control.State = Layout();
        var cut = await RenderStatusAsync();
        Assert.That(ResetButton(cut).ClassList, Does.Contain("dcc-b").And.Contain("dcc-b--sm"));
    }

    [Test]
    public async Task The_board_is_cards_in_a_main_column_and_down_the_side() {
        _control.State = Layout();
        var cut = await RenderStatusAsync();
        var board = cut.Find(".dcc-status-page > .dcc-listpage.dcc-status-board");
        Assert.Multiple(() => {
            Assert.That(board.Children.Select(c => c.ClassName), Is.EqualTo(new[] { "dcc-status-main", "dcc-status-side" }));
            Assert.That(cut.FindAll(".dcc-status-side > .dcc-board-section").Select(s => s.Id), Is.EqualTo(new[] { "dcc-routes", "dcc-trains", "dcc-connections" }));
            Assert.That(cut.FindAll(".dcc-status-board .dcc-board-section").All(s => s.ClassList.Contains("dcc-card")), Is.True);
            Assert.That(cut.Find(".dcc-status-controls").PreviousElementSibling!.ClassList, Does.Not.Contain("dcc-card"), "the controls follow the title, not in a card");
        });
    }

    [Test]
    public async Task The_search_box_says_what_it_finds() {
        _control.State = Layout();
        var cut = await RenderStatusAsync();
        Assert.That(cut.Find(".dcc-status-controls input[type=search]").GetAttribute("placeholder"), Is.EqualTo("Name or area"));
    }

    [Test]
    public async Task With_no_locos_the_side_has_no_trains_card() {
        var layout = Layout();
        _control.State = layout with { Config = layout.Config with { Locos = [] }, Locos = [] };
        var cut = await RenderStatusAsync();
        Assert.That(cut.FindAll("#dcc-trains"), Is.Empty);
    }

    private async Task<IRenderedComponent<Status>> RenderStatusAsync(string address = "status") {
        _session = await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo(address);
        return _ctx.Render<Status>(p => p.AddCascadingValue(_session.State!));
    }

    /// <summary>How often the page itself has rendered: bUnit's <c>RenderCount</c> on the page counts its children's renders too.</summary>
    private static int PageRenders(IRenderedComponent<Status> cut) => cut.Instance.Renders;

    private static IElement Section(IRenderedComponent<Status> cut, string name) => cut.Find($"section#dcc-{name}");

    private static string CountOf(IRenderedComponent<Status> cut, string name) =>
        Section(cut, name).QuerySelector(".dcc-section-count")!.TextContent.Trim();

    private static IReadOnlyList<string> AreaTitles(IRenderedComponent<Status> cut, string name) =>
        Section(cut, name).QuerySelectorAll("h3").Select(h => h.TextContent.Trim()).ToList();

    /// <summary>What each item in the section says it is: its accessible name up to the first comma ("Turnout t1 Main crossover").</summary>
    private static IReadOnlyList<string> ItemsIn(IRenderedComponent<Status> cut, string name) =>
        Section(cut, name).QuerySelectorAll(".dcc-chip, .dcc-loco-row").Select(e => e.GetAttribute("aria-label")!.Split(',')[0]).ToList();

    private static IElement AreaButton(IRenderedComponent<Status> cut, string text) =>
        cut.FindAll(".dcc-area-filter button").Single(b => b.TextContent.Trim() == text);

    private static IElement Switch(IRenderedComponent<Status> cut) => cut.Find("input[role=switch]");

    private static IElement ResetButton(IRenderedComponent<Status> cut) => cut.Find("button.dcc-reset-turnouts");

    private IReadOnlyList<NotificationMessage> Notifications() => _ctx.Services.GetRequiredService<NotificationService>().Messages.ToList();

    private static IReadOnlyList<string?> ChipNames(IRenderedComponent<Status> cut) =>
        cut.FindAll("button.dcc-chip").Select(b => b.GetAttribute("aria-label")).ToList();
}
