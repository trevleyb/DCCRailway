using DCCRailway.Client;
using AngleSharp.Dom;
using Bunit;
using Bunit.TestDoubles;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Web.Components;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

[TestFixture]
public class AccessoriesPageTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _control = new FakeControl();
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    // ---- the heading and the tabs

    [Test]
    public async Task Every_kind_can_import_a_jmri_panel_file_from_the_title() {
        var cut = await RenderAsync();
        Assert.That(cut.FindAll(".dcc-ptitle a").Single(a => a.TextContent.Trim() == "Import").GetAttribute("href"),
            Is.EqualTo("settings/import?format=jmri-panel"));
    }

    [Test]
    public async Task Heading_is_accessories_and_the_tabs_carry_their_counts() {
        _control.State = Layout();
        var cut = await RenderAsync();

        Assert.Multiple(() => {
            Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Accessories"));
            Assert.That(TabLabels(cut), Is.EqualTo(new[] { "Turnouts, 3", "Lights, 2", "Sensors, 2", "Signals, 1", "Blocks, 2", "Turntables, 0" }));
        });
    }

    [Test]
    public async Task The_address_chooses_the_kind_and_an_unknown_kind_shows_turnouts() {
        _control.State = Layout();

        var turnouts = await RenderAsync("accessories/turnouts");
        Assert.That(Ids(turnouts), Is.EqualTo(new[] { "t1", "t2", "t3" }), "turnouts across areas");

        await _ctx.DisposeComponentsAsync();
        var sensors = await RenderAsync("accessories/sensors");
        Assert.That(Ids(sensors), Is.EqualTo(new[] { "sa", "sb" }));

        await _ctx.DisposeComponentsAsync();
        var unknown = await RenderAsync("accessories/nonsense");
        Assert.That(Ids(unknown), Is.EqualTo(new[] { "t1", "t2", "t3" }), "an unknown kind shows turnouts");

        await _ctx.DisposeComponentsAsync();
        var bare = await RenderAsync("accessories");
        Assert.That(Ids(bare), Is.EqualTo(new[] { "t1", "t2", "t3" }), "no kind shows turnouts");
    }

    // ---- trying them from the list (look fixes)

    [Test]
    public async Task A_turnout_row_closes_and_throws() {
        _control.State = Layout();
        var cut = await RenderAsync("accessories/turnouts");

        RowButton(cut, "t2", "Throw").Click();
        cut.WaitForAssertion(() => Assert.That(_control.Calls, Does.Contain(("SetTurnoutAsync", new object?[] { "t2", DCCTurnoutState.Thrown })).Using(CallComparer)), Wait);
        RowButton(cut, "t2", "Close").Click();
        cut.WaitForAssertion(() => Assert.That(_control.Calls, Does.Contain(("SetTurnoutAsync", new object?[] { "t2", DCCTurnoutState.Closed })).Using(CallComparer)), Wait);
        Assert.That(RowOf(cut, "t2").QuerySelectorAll(".dcc-row-actions button").Select(b => b.GetAttribute("aria-label")),
            Is.EqualTo(new[] { "Close t2", "Throw t2" }), "each says which turnout");
    }

    [Test]
    public async Task A_light_row_switches() {
        _control.State = Layout();
        var cut = await RenderAsync("accessories/lights");

        RowButton(cut, "lt2", "On").Click();
        cut.WaitForAssertion(() => Assert.That(_control.Calls, Does.Contain(("SetLightAsync", new object?[] { "lt2", true })).Using(CallComparer)), Wait);
        RowButton(cut, "lt2", "Off").Click();
        cut.WaitForAssertion(() => Assert.That(_control.Calls, Does.Contain(("SetLightAsync", new object?[] { "lt2", false })).Using(CallComparer)), Wait);
        Assert.That(cut.FindAll(".dcc-row-actions"), Has.Count.EqualTo(2), "a row each");
        Assert.That(RowOf(cut, "lt2").QuerySelectorAll(".dcc-row-actions button").Select(b => b.TextContent.Trim()), Is.EqualTo(new[] { "Off", "On" }), "the prototype's order");
    }

    [Test]
    public async Task A_refused_action_says_why_in_the_row() {
        _control.State = Layout();
        _control.OnCall = method => method == "SetTurnoutAsync" ? throw new InvalidOperationException("the command station is not connected") : Task.CompletedTask;
        var cut = await RenderAsync("accessories/turnouts");

        RowButton(cut, "t2", "Throw").Click();

        cut.WaitForAssertion(() => Assert.That(RowOf(cut, "t2").QuerySelector(".dcc-row-error")?.TextContent.Trim(),
            Is.EqualTo("Not thrown: the command station is not connected")), Wait);
        Assert.That(RowOf(cut, "t1").QuerySelector(".dcc-row-error"), Is.Null, "only in its own row");
    }

    [Test] // final review: with the link lost the buttons are off and the row says why, and come back with the link
    public async Task Turnout_actions_are_disabled_while_the_link_is_lost() {
        _control.State = Layout();
        var cut = await RenderAsync("accessories/turnouts");

        await _control.RaiseAsync(new ConnectionStateChanged(DCCRailway.Client.RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable"));

        cut.WaitForAssertion(() => {
            Assert.That(RowButton(cut, "t2", "Throw").HasAttribute("disabled"), Is.True);
            Assert.That(RowOf(cut, "t2").QuerySelector(".dcc-row-actions")!.GetAttribute("title"), Is.EqualTo("Not connected to the server"));
            Assert.That(RowOf(cut, "t2").QuerySelector(".dcc-lampdot")!.ClassList, Does.Contain("dcc-lampdot--unknown"), "the Now lamp goes grey");
        }, Wait);
    }

    [Test]
    public async Task Sensors_and_blocks_have_no_row_actions() {
        _control.State = Layout();
        Assert.That((await RenderAsync("accessories/sensors")).FindAll(".dcc-row-actions"), Is.Empty);
        await _ctx.DisposeComponentsAsync();
        Assert.That((await RenderAsync("accessories/blocks")).FindAll(".dcc-row-actions"), Is.Empty);
    }

    private static IElement RowButton(IRenderedComponent<Accessories> cut, string id, string text) =>
        RowOf(cut, id).QuerySelectorAll(".dcc-row-actions button").FirstOrDefault(b => b.TextContent.Trim() == text)
        ?? throw new AssertionException($"no {text} in row {id}: {RowOf(cut, id).OuterHtml}");

    private static readonly IEqualityComparer<(string Method, object?[] Args)> CallComparer =
        EqualityComparer<(string Method, object?[] Args)>.Create((a, b) => a.Method == b.Method && a.Args.SequenceEqual(b.Args));

    // ---- order and columns

    [Test]
    public async Task Rows_are_in_area_order_with_no_area_last_and_in_id_order() {
        _control.State = Layout();
        var cut = await RenderAsync();

        Assert.Multiple(() => {
            Assert.That(Ids(cut), Is.EqualTo(new[] { "t1", "t2", "t3" }), "by area, then natural id order");
            Assert.That(cut.FindAll("tbody tr").Select(r => Cells(r)[1]), Is.EqualTo(new[] { "Main line", "Yard", "—" }), "No area last, a dash");
        });
    }

    [Test]
    public async Task The_table_has_the_kinds_headings() {
        _control.State = Layout();
        var cut = await RenderAsync("accessories/sensors");
        Assert.Multiple(() => {
            Assert.That(cut.FindAll("table.dcc-list[data-kind=accessories] th").Select(t => t.TextContent.Trim()),
                Is.EqualTo(new[] { "Name", "Area", "Wired to", "Sensor no.", "Used by", "Now", "" }));
            Assert.That(cut.FindAll("th").Select(t => t.ClassList.Contains("dcc-col-hide-phone")),
                Is.EqualTo(new[] { false, true, true, true, true, false, false }), "a phone keeps the name, what it is now and the action");
        });
    }

    [Test]
    public async Task Turnout_row_shows_its_columns() {
        _control.State = Layout();
        var cut = await RenderAsync("accessories/turnouts");

        var row = RowOf(cut, "t1");
        Assert.Multiple(() => {
            Assert.That(Cells(row), Is.EqualTo(new[] { "t1 Main crossover", "Main line", "sim, accessory 1", "s9", "—", "Closed" }));
            Assert.That(row.QuerySelector(".dcc-lampword")!.GetAttribute("aria-label"), Does.StartWith("Turnout t1"));
        });
    }

    [Test]
    public async Task Light_row_shows_its_columns() {
        _control.State = Layout();
        var cut = await RenderAsync("accessories/lights");
        Assert.That(Cells(RowOf(cut, "lt1")), Is.EqualTo(new[] { "lt1", "Main line", "sim, accessory 20", "Inverted", "—", "Off" }));
    }

    [Test]
    public async Task Sensor_rows_show_the_input_or_the_aiu() {
        _control.State = Layout();
        var cut = await RenderAsync("accessories/sensors");

        Assert.Multiple(() => {
            Assert.That(Cells(RowOf(cut, "sa")), Is.EqualTo(new[] { "sa", "Main line", "sim, input 3", "3", "Up loop", "Free" }));
            Assert.That(Cells(RowOf(cut, "sb"))[2], Is.EqualTo("sim, AIU cab 2, input 5"));
        });
    }

    [Test]
    public async Task Block_row_shows_its_detector() {
        _control.State = Layout();
        var cut = await RenderAsync("accessories/blocks");
        Assert.That(Cells(RowOf(cut, "b1")), Is.EqualTo(new[] { "b1 Up loop", "Main line", "sa, sb", "—", "—", "Free" }));
    }

    [Test]
    public async Task Signal_row_shows_its_mast() {
        _control.State = Layout();
        var cut = await RenderAsync("accessories/signals");
        Assert.That(Cells(RowOf(cut, "M1")), Is.EqualTo(new[] { "M1", "Main line", "—", "0 heads, demo", "—", "Stop" }));
    }

    // ---- picking a row

    [Test]
    public async Task The_table_is_one_tab_stop_and_the_arrow_keys_move_between_rows() {
        _control.State = Layout();
        var cut = await RenderAsync("accessories/turnouts");
        Assert.That(cut.FindAll("tbody tr").Select(r => r.GetAttribute("tabindex")), Is.EqualTo(new[] { "0", "-1", "-1" }), "R13: only the picked row");

        RowOf(cut, "t1").KeyDown(new KeyboardEventArgs { Key = "ArrowDown" });
        Assert.Multiple(() => {
            Assert.That(RowOf(cut, "t2").GetAttribute("aria-current"), Is.EqualTo("true"));
            Assert.That(RowOf(cut, "t2").GetAttribute("tabindex"), Is.EqualTo("0"));
            Assert.That(_ctx.JSInterop.Invocations.Any(i => i.Identifier == "focusRow"), Is.True, "the focus follows");
        });
        RowOf(cut, "t2").KeyDown(new KeyboardEventArgs { Key = "ArrowUp" });
        RowOf(cut, "t1").KeyDown(new KeyboardEventArgs { Key = "ArrowUp" });
        Assert.That(RowOf(cut, "t1").GetAttribute("aria-current"), Is.EqualTo("true"), "stays on the first row");
    }

    [Test]
    public async Task Before_the_layout_answers_the_page_says_so() {
        _control.State = Layout();
        _control.SnapshotError = new InvalidOperationException(StateMirror.UnavailableText);
        var cut = await RenderAsync("accessories/turnouts");
        Assert.That(cut.Find(".dcc-section-empty").TextContent, Is.EqualTo("Waiting for the layout…"));
    }

    [Test]
    public async Task Picking_a_row_shows_its_details_and_puts_it_in_the_address() {
        _control.State = Layout();
        var cut = await RenderAsync("accessories/turnouts");

        Assert.That(cut.Find("aside.dcc-details .dcc-card-h-title").TextContent, Is.EqualTo("t1 Main crossover"), "the first row, at first");
        RowOf(cut, "t2").Click();

        Assert.Multiple(() => {
            Assert.That(RowOf(cut, "t2").ClassList, Does.Contain("is-selected"));
            Assert.That(RowOf(cut, "t2").GetAttribute("aria-current"), Is.EqualTo("true"), "R13: aria-selected means nothing on a plain table's row");
            Assert.That(RowOf(cut, "t1").HasAttribute("aria-current"), Is.False);
            Assert.That(RowOf(cut, "t1").ClassList, Does.Not.Contain("is-selected"));
            Assert.That(cut.Find("aside.dcc-details .dcc-card-h-title").TextContent, Is.EqualTo("t2 Yard entry"));
            Assert.That(cut.FindAll("aside.dcc-details dt").Select(d => d.TextContent), Is.EqualTo(new[] { "Moves", "Position reported by", "When the layout starts", "Used by" }));
            Assert.That(Nav.Uri, Does.Contain("item=t2"));
            Assert.That(cut.FindAll("aside.dcc-details a").Select(a => a.TextContent.Trim()), Is.EqualTo(new[] { "Show on plan", "Edit" }));
        });
    }

    [Test]
    public async Task A_picked_item_that_goes_falls_back_to_the_first_row() {
        _control.State = Layout();
        var cut = await RenderAsync("accessories/turnouts?item=t2");
        Assert.That(cut.Find("aside.dcc-details .dcc-card-h-title").TextContent, Is.EqualTo("t2 Yard entry"));

        var s = _control.State;
        _control.State = s with { Config = s.Config with { Turnouts = s.Config.Turnouts.Where(t => t.Id != "t2").ToList() } };
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { "turnouts" }, []));

        cut.WaitForAssertion(() => Assert.That(cut.Find("aside.dcc-details .dcc-card-h-title").TextContent, Is.EqualTo("t1 Main crossover")), Wait);
    }

    [Test]
    public async Task An_empty_kind_has_no_details_panel() {
        _control.State = Layout();
        var cut = await RenderAsync("accessories/turntables");
        Assert.Multiple(() => {
            Assert.That(cut.FindAll("aside.dcc-details"), Is.Empty);
            Assert.That(cut.FindAll("table"), Is.Empty);
        });
    }

    [Test]
    public async Task Showing_n_of_m_follows_the_search() {
        _control.State = Layout();
        var cut = await RenderAsync("accessories/turnouts");
        Assert.That(cut.Find(".dcc-list-foot").TextContent.Trim(), Is.EqualTo("Showing 3 of 3."));
        cut.Find(".dcc-fsearch input").Input("yard");
        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-list-foot").TextContent.Trim(), Is.EqualTo("Showing 1 of 3.")), Wait);
    }

    [Test]
    public async Task Close_and_throw_say_the_styles_words() {
        _control.State = Layout();
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo("accessories/turnouts");
        var heritage = StateWords.Of(Styles.Find(null, "heritage"));
        var cut = _ctx.Render<Accessories>(p => p.Add(c => c.Kind, "turnouts").AddCascadingValue(_session.State!).AddCascadingValue(heritage));
        Assert.That(RowOf(cut, "t1").QuerySelectorAll(".dcc-row-actions button").Select(b => b.TextContent.Trim()), Is.EqualTo(new[] { "Normal", "Reverse" }));
    }

    [Test]
    public async Task The_pressed_half_is_the_turnouts_position() {
        _control.State = Layout();
        SetTurnout("t2", DCCTurnoutState.Thrown);
        var cut = await RenderAsync("accessories/turnouts");
        Assert.That(RowOf(cut, "t2").QuerySelectorAll(".dcc-row-actions button").Select(b => b.GetAttribute("aria-pressed")), Is.EqualTo(new[] { "false", "true" }));
    }

    // ---- the item link

    [Test]
    public async Task Each_item_links_to_its_page_and_carries_the_lists_address_as_the_return() {
        _control.State = Layout();
        var cut = await RenderAsync("accessories/turnouts");

        var href = cut.FindAll("aside.dcc-details a").Single(a => a.TextContent.Trim() == "Edit").GetAttribute("href");
        Assert.That(href, Is.EqualTo("accessories/turnouts/t1?return=" + Uri.EscapeDataString("/accessories/turnouts")));
    }

    [Test]
    public async Task The_return_carries_the_area_and_search() {
        _control.State = Layout();
        var cut = await RenderAsync("accessories/turnouts?area=Yard&q=entry");

        var href = cut.FindAll("aside.dcc-details a").Single(a => a.TextContent.Trim() == "Edit").GetAttribute("href");
        var expected = "/accessories/turnouts?area=Yard&q=entry";
        Assert.That(href, Is.EqualTo("accessories/turnouts/t2?return=" + Uri.EscapeDataString(expected)));
    }

    // ---- search, area and the address

    [Test]
    public async Task Search_narrows_the_rows_and_the_address_follows() {
        _control.State = Layout();
        var cut = await RenderAsync("accessories/turnouts");

        cut.Find("input[type=search]").Input("yard");

        Assert.Multiple(() => {
            Assert.That(Ids(cut), Is.EqualTo(new[] { "t2" }));
            Assert.That(Nav.Uri, Is.EqualTo(Nav.BaseUri + "accessories/turnouts?q=yard"));
            Assert.That(Nav.History.First().Options.ReplaceHistoryEntry, Is.True, "typing does not fill the history");
        });
    }

    [Test]
    public async Task The_area_filter_narrows_the_rows_and_the_address_follows() {
        _control.State = Layout();
        var cut = await RenderAsync("accessories/turnouts");

        AreaButton(cut, "Yard").Click();

        Assert.Multiple(() => {
            Assert.That(Ids(cut), Is.EqualTo(new[] { "t2" }));
            Assert.That(Nav.Uri, Is.EqualTo(Nav.BaseUri + "accessories/turnouts?area=Yard"));
        });
    }

    [Test]
    public async Task Filtering_that_leaves_no_rows_says_nothing_matches() {
        _control.State = Layout();
        var cut = await RenderAsync("accessories/turnouts");

        cut.Find("input[type=search]").Input("nothingmatches");

        Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-grid-item"), Is.Empty);
            Assert.That(cut.Markup, Does.Contain("Nothing here matches"));
        });
    }

    [Test]
    public async Task Changing_tab_navigates_to_the_kind_clearing_the_area_and_search() {
        _control.State = Layout();
        var cut = await RenderAsync("accessories/turnouts?area=Yard&q=entry");
        Assert.That(Ids(cut), Is.EqualTo(new[] { "t2" }));

        TabFor(cut, "Lights").Click();

        // The address holds the new kind, with the area and search dropped; the router then serves /accessories/lights.
        cut.WaitForAssertion(() => Assert.That(Nav.Uri, Is.EqualTo(Nav.BaseUri + "accessories/lights")), Wait);
    }

    [Test]
    public async Task Opening_a_kind_shows_it_with_no_area_or_search() {
        _control.State = Layout();
        var cut = await RenderAsync("accessories/lights");

        Assert.Multiple(() => {
            Assert.That(Ids(cut), Is.EqualTo(new[] { "lt1", "lt2" }));
            Assert.That(cut.Find("input[type=search]").GetAttribute("value") ?? "", Is.Empty);
            Assert.That(cut.FindAll(".dcc-list-filter a[aria-current=true]").Single().TextContent.Trim(), Is.EqualTo("All areas"));
        });
    }

    [Test]
    public async Task The_address_sets_the_area_and_search_on_opening() {
        _control.State = Layout();
        var cut = await RenderAsync("accessories/turnouts?area=Yard&q=t");

        Assert.Multiple(() => {
            Assert.That(AreaButton(cut, "Yard").GetAttribute("aria-current"), Is.EqualTo("true"));
            Assert.That(cut.Find("input[type=search]").GetAttribute("value"), Is.EqualTo("t"));
            Assert.That(Ids(cut), Is.EqualTo(new[] { "t2" }));
        });
    }

    // ---- the add buttons

    [Test]
    public async Task The_add_buttons_follow_the_kind_and_only_some_have_a_range() {
        _control.State = Layout();

        var turnouts = await RenderAsync("accessories/turnouts");
        Assert.Multiple(() => {
            Assert.That(AddButtons(turnouts).Select(a => a.TextContent.Trim()), Is.EqualTo(new[] { "+ Add a turnout", "Add several" }));
            Assert.That(AddButtons(turnouts)[0].GetAttribute("href"), Does.StartWith("add/turnouts?return="));
            Assert.That(AddButtons(turnouts)[1].GetAttribute("href"), Does.StartWith("add/turnouts/range?return="));
        });

        await _ctx.DisposeComponentsAsync();
        var blocks = await RenderAsync("accessories/blocks");
        Assert.That(AddButtons(blocks).Select(a => a.TextContent.Trim()), Is.EqualTo(new[] { "+ Add a block" }), "no range for blocks");
    }

    // ---- empty and re-reading

    [Test]
    public async Task A_kind_with_no_items_says_so_and_shows_the_add_buttons() {
        _control.State = Layout() with {
            Config = Layout().Config with { Turnouts = [] }, Turnouts = []
        };
        var cut = await RenderAsync("accessories/turnouts");

        Assert.Multiple(() => {
            Assert.That(cut.Markup, Does.Contain("No turnouts yet"));
            Assert.That(cut.FindAll(".dcc-grid-item"), Is.Empty);
            Assert.That(AddButtons(cut).Select(a => a.TextContent.Trim()), Is.EqualTo(new[] { "+ Add a turnout", "Add several" }));
        });
    }

    [Test]
    public async Task A_config_change_that_adds_and_removes_an_item_updates_the_rows() {
        _control.State = Layout();
        var cut = await RenderAsync("accessories/turnouts");
        Assert.That(Ids(cut), Is.EqualTo(new[] { "t1", "t2", "t3" }));

        var s = _control.State;
        _control.State = s with {
            Config = s.Config with {
                Turnouts = [
                    new TurnoutConfig("t1", "sim", 1, "thrown", "s9") { Name = "Main crossover", Area = "Main line" },
                    new TurnoutConfig("t4", "sim", 4) { Area = "Yard" } // t2 removed, t4 added
                ]
            },
            Turnouts = [
                s.Turnouts.Single(t => t.Id == "t1"),
                new TurnoutSnapshot("t4", "sim", 4, null, DCCTurnoutState.Closed)
            ]
        };
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { "turnouts" }, []));

        cut.WaitForAssertion(() => Assert.That(Ids(cut), Is.EqualTo(new[] { "t1", "t4" })), Wait);
        Assert.That(_ctx.Renderer.UnhandledException.IsCompleted, Is.False, "nothing thrown");
    }

    // ---- a big layout: one event renders one chip, not the page

    [Test]
    public async Task With_300_turnouts_one_event_renders_one_chip_and_not_the_page() {
        var turnouts = Enumerable.Range(1, 300).Select(i => new TurnoutConfig($"t{i}", "sim", i)).ToList();
        var snapshot = FakeControl.SnapshotOf(turnouts: turnouts);
        _control.State = snapshot with {
            Turnouts = snapshot.Turnouts.Select(t => t with { Position = DCCTurnoutState.Closed }).ToList()
        };
        var cut = await RenderAsync("accessories/turnouts");
        var chips = cut.FindComponents<TurnoutChip>();
        Assert.That(chips, Has.Count.EqualTo(300));
        var t7 = chips.Single(c => c.Instance.TurnoutId == "t7");
        var t8 = chips.Single(c => c.Instance.TurnoutId == "t8");
        var delivered = DeliveredAfterThePage(StateKind.Turnout);
        var before = chips.ToDictionary(c => c.Instance.TurnoutId, c => c.RenderCount);
        var reads = cut.Instance.Reads;

        SetTurnout("t7", DCCTurnoutState.Thrown);
        await _control.RaiseAsync(new TurnoutPositionChanged("t7", DCCTurnoutState.Thrown, TurnoutSource.Feedback));

        Assert.That(() => delivered(), Is.EqualTo(1).After(5000, 10));
        cut.WaitForAssertion(() => Assert.That(t7.Find(".dcc-lampword").GetAttribute("aria-label"), Is.EqualTo("Turnout t7, thrown")), Wait);
        Assert.Multiple(() => {
            Assert.That(t7.RenderCount, Is.GreaterThan(before["t7"]), "the turnout's own chip renders");
            Assert.That(t8.RenderCount, Is.EqualTo(before["t8"]), "another chip does not render");
            Assert.That(chips.Where(c => c.RenderCount != before[c.Instance.TurnoutId]).Select(c => c.Instance.TurnoutId),
                Is.EqualTo(new[] { "t7" }), "of the 300 chips, only its own renders");
            Assert.That(cut.Instance.Reads, Is.EqualTo(reads), "the page does not re-read its rows for an item's event");
        });
    }

    [Test]
    public async Task Accessories_signals_links_to_signal_systems() {
        var signals = await RenderAsync("accessories/signals");

        Assert.That(signals.FindAll("a").Single(a => a.TextContent.Trim() == "Signal systems").GetAttribute("href"), Is.EqualTo("signal-systems"));
    }

    // ---- helpers

    private BunitNavigationManager Nav => (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();

    /// <summary>
    /// A layout with every accessory kind over two areas: turnouts (t1 Main line with feedback, t2 Yard, t3 no area),
    /// lights (lt1 inverted, lt2), sensors (sa by number, sb by AIU), blocks (b1 with sensors, b2), and one signal (M1 with a
    /// rule pattern). Routes are left out: they are not an accessory kind.
    /// </summary>
    private static RailwaySnapshot Layout() {
        var connections = new[] { new ConnectionConfig { Id = "sim", Plugin = "Simulator" } };
        TurnoutConfig[] turnouts = [
            new TurnoutConfig("t1", "sim", 1, "thrown", "s9") { Name = "Main crossover", Area = "Main line" },
            new TurnoutConfig("t2", "sim", 2) { Name = "Yard entry", Area = "Yard" },
            new TurnoutConfig("t3", "sim", 3)
        ];
        LightConfig[] lights = [new LightConfig("lt1", "sim", 20, Invert: true) { Area = "Main line" }, new LightConfig("lt2", "sim", 21) { Area = "Yard" }];
        SensorConfig[] sensors = [
            new SensorConfig("sa", "sim", 3, null) { Area = "Main line" },
            new SensorConfig("sb", "sim", null, "2:5") { Area = "Yard" }
        ];
        BlockConfig[] blocks = [new BlockConfig("b1", ["sa", "sb"]) { Name = "Up loop", Area = "Main line" }, new BlockConfig("b2", []) { Area = "Yard" }];
        MastConfig[] signals = [
            new MastConfig("M1", "demo", [], Rules: new Dictionary<string, string> { ["pattern"] = "block-signal", ["next"] = "b1" }) { Area = "Main line" }
        ];
        var config = new ConfigSnapshot("test", null, RailwayConfig.DefaultRouteStepMs, connections, [], turnouts, lights, sensors, blocks, [], signals, []);
        return new RailwaySnapshot(config,
            connections.Select(c => new ConnectionSnapshot(c.Id, c.Plugin, ConnectionState.Connected, true, null)).ToList(),
            [],
            [
                new TurnoutSnapshot("t1", "sim", 1, null, DCCTurnoutState.Closed), new TurnoutSnapshot("t2", "sim", 2, null, DCCTurnoutState.Closed),
                new TurnoutSnapshot("t3", "sim", 3, null, DCCTurnoutState.Closed)
            ],
            [new LightSnapshot("lt1", "sim", 20, false), new LightSnapshot("lt2", "sim", 21, false)],
            [new SensorSnapshot("sa", "sim", "3", "occupancy", false, false), new SensorSnapshot("sb", "sim", "2:5", "occupancy", false, false)],
            [new BlockSnapshot("b1", ["sa", "sb"], false), new BlockSnapshot("b2", [], false)],
            [new SignalSnapshot("M1", "demo", "stop", false, true)],
            [],
            1);
    }

    private static string? Fact(IRenderedComponent<Accessories> cut, string term) {
        var dts = cut.FindAll("aside.dcc-details dt").ToList();
        var i = dts.FindIndex(d => d.TextContent.Trim() == term);
        return i < 0 ? null : cut.FindAll("aside.dcc-details dd")[i].TextContent.Trim();
    }

    [Test] // final review of R4a: the details read state the page did not watch
    public async Task A_signals_details_follow_it_being_held() {
        _control.State = Layout();
        var cut = await RenderAsync("accessories/signals");
        Assert.That(Fact(cut, "Held by hand"), Is.EqualTo("No"));

        _control.State = _control.State with { Signals = [new SignalSnapshot("M1", "demo", "stop", true, true)] };
        await _control.RaiseAsync(new DCCRailway.Service.Rules.SignalStateChanged("M1", "stop", true, true));

        cut.WaitForAssertion(() => Assert.That(Fact(cut, "Held by hand"), Is.EqualTo("Yes")), Wait);
    }

    [Test]
    public async Task A_blocks_train_column_follows_its_tag() {
        _control.State = Layout();
        var cut = await RenderAsync("accessories/blocks");
        Assert.That(Cells(RowOf(cut, "b1"))[4], Is.EqualTo("—"));

        _control.State = _control.State with { Blocks = [new BlockSnapshot("b1", ["sa", "sb"], true) { Tag = "4204" }, new BlockSnapshot("b2", [], false)] };
        await _control.RaiseAsync(new BlockTagChanged("b1", "4204"));

        cut.WaitForAssertion(() => Assert.That(Cells(RowOf(cut, "b1"))[4], Is.EqualTo("4204")), Wait);
    }

    private void SetTurnout(string id, DCCTurnoutState position) =>
        _control.State = _control.State with { Turnouts = _control.State.Turnouts.Select(t => t.Id == id ? t with { Position = position } : t).ToList() };

    /// <summary>
    /// Renders the page at <paramref name="address"/> (relative to the base), as the router would: the kind in the path is
    /// supplied as the <c>Kind</c> route parameter (bUnit's Render does not bind path parameters itself), the query by the
    /// fake navigation.
    /// </summary>
    private async Task<IRenderedComponent<Accessories>> RenderAsync(string address = "accessories") {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo(address);
        var path = address.Split('?')[0].Trim('/');
        var kind = path.StartsWith("accessories/", StringComparison.Ordinal) ? path["accessories/".Length..] : null;
        return _ctx.Render<Accessories>(p => {
            if (kind is not null) p.Add(c => c.Kind, kind);
            p.AddCascadingValue(_session!.State!);
        });
    }

    private Func<int> DeliveredAfterThePage(StateKind kind) {
        var count = 0;
        _session!.State!.Watch(kind, why => {
            if (why == Wake.Item) _ = _ctx.Renderer.Dispatcher.InvokeAsync(() => count++);
        });
        return () => count;
    }

    private static IReadOnlyList<string> TabLabels(IRenderedComponent<Accessories> cut) =>
        cut.FindAll(".dcc-list-tabs a").Select(e => e.TextContent.Trim()).ToList();

    private static IElement TabFor(IRenderedComponent<Accessories> cut, string title) =>
        cut.FindAll(".dcc-list-tabs a").First(e => e.TextContent.Trim().StartsWith(title));

    private static IElement RowOf(IRenderedComponent<Accessories> cut, string id) =>
        cut.FindAll("tbody tr").Single(r => r.GetAttribute("data-id") == id);

    private static IReadOnlyList<string> Ids(IRenderedComponent<Accessories> cut) =>
        cut.FindAll("tbody tr").Select(e => e.GetAttribute("data-id")!).ToList();

    /// <summary>A row's text cells: Name, Area, Wired to, the kind's two, Now.</summary>
    private static IReadOnlyList<string> Cells(IElement row) => row.QuerySelectorAll("td").Take(6).Select(td => td.TextContent.Trim()).ToList();

    private static IElement AreaButton(IRenderedComponent<Accessories> cut, string text) =>
        cut.FindAll(".dcc-list-filter a").Single(b => b.TextContent.Trim() == text || b.TextContent.Trim().StartsWith(text + ","));

    private static IReadOnlyList<IElement> AddButtons(IRenderedComponent<Accessories> cut) =>
        cut.FindAll(".dcc-ptitle a.dcc-b").Where(a => a.TextContent.Trim().StartsWith("+ Add") || a.TextContent.Trim() == "Add several").ToList();
}
