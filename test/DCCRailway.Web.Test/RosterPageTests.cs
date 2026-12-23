using AngleSharp.Dom;
using Bunit;
using Bunit.TestDoubles;
using DCCRailway.Service.Config;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using Roster = DCCRailway.Web.Pages.Roster;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>The Roster page: the locos in a virtualised grid, with search, tag, status and sort in the address.</summary>
[TestFixture]
public class RosterPageTests {
    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _control = new FakeControl(RosterTests.Locos() is var c ? FakeControl.SnapshotOf(locos: c.Locos) : null);
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    private BunitNavigationManager Nav => (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();

    private async Task<IRenderedComponent<Roster>> RenderAsync(string address = "roster") {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo(address);
        return _ctx.Render<Roster>(p => p.AddCascadingValue(_session!.State!));
    }

    private static IReadOnlyList<string> Ids(IRenderedComponent<Roster> cut) =>
        cut.FindAll("tbody tr[data-id]").Select(e => e.GetAttribute("data-id")!).ToList();

    private static IElement RowOf(IRenderedComponent<Roster> cut, string id) => cut.FindAll("tbody tr[data-id]").Single(r => r.GetAttribute("data-id") == id);

    [Test]
    public async Task The_roster_has_the_prototypes_title_tabs_and_columns() {
        var cut = await RenderAsync();

        Assert.Multiple(() => {
            Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Roster"));
            Assert.That(cut.FindAll(".dcc-ptitle a.dcc-b").Select(a => a.TextContent.Trim()),
                Is.EqualTo(new[] { "Import from JMRI", "+ Add a loco" }), "reading a loco on the programming track waits for R5's decoder page");
            Assert.That(cut.FindAll(".dcc-list-tabs a").Select(a => a.TextContent.Trim()), Is.EqualTo(new[] { "Locos, 4", "Rolling stock, 0", "Consists, 0" }));
            Assert.That(cut.FindAll("table.dcc-list[data-kind=roster] th").Select(t => t.TextContent.Trim()),
                Is.EqualTo(new[] { "Name", "Railway and number", "Address", "Decoder", "Runs through", "Now", "" }));
            Assert.That(Ids(cut), Is.EqualTo(new[] { "gp9", "cn900", "rs3", "switcher" }), "by name, else id");
        });
    }

    [Test]
    public async Task A_loco_row_reads_like_the_prototype() {
        var cut = await RenderAsync();
        var cells = RowOf(cut, "gp9").QuerySelectorAll("td").Select(td => td.TextContent.Trim()).ToList();

        Assert.Multiple(() => {
            Assert.That(RowOf(cut, "gp9").QuerySelector(".dcc-badge")!.TextContent.Trim(), Is.EqualTo("4204"));
            Assert.That(RowOf(cut, "gp9").QuerySelector(".dcc-badge")!.HasAttribute("style"), Is.False, "no inline colour: a class from the stylesheet");
            Assert.That(RowOf(cut, "gp9").QuerySelector(".dcc-badge")!.ClassList, Does.Contain("dcc-badge--0"));
            Assert.That(cells.Take(5), Is.EqualTo(new[] { "4204GP9", "CN 4204, GP9", "3204, long", "—", "sim" }));
            Assert.That(cells[6], Is.EqualTo("Drive"));
            Assert.That(RowOf(cut, "gp9").QuerySelector("a.dcc-b--primary")!.GetAttribute("href"), Is.EqualTo("throttle?loco=gp9"));
            Assert.That(RowOf(cut, "rs3").QuerySelectorAll("td").Take(3).Select(td => td.TextContent.Trim()), Is.EqualTo(new[] { "7rs3", "—", "7, short" }),
                "no road number: the badge carries the address");
        });
    }

    [Test]
    public async Task Picking_a_loco_shows_its_photo_box_and_facts() {
        var cut = await RenderAsync();
        RowOf(cut, "switcher").Click();

        Assert.Multiple(() => {
            Assert.That(cut.Find("aside.dcc-details .dcc-card-h-title").TextContent, Is.EqualTo("Switcher"));
            Assert.That(cut.Find("aside.dcc-details .dcc-photo-empty").TextContent.Trim(), Is.EqualTo("No photo"));
            Assert.That(cut.FindAll("aside.dcc-details dt").Select(d => d.TextContent), Is.EqualTo(new[] { "Railway and number", "Decoder", "Functions", "Last run" }));
            Assert.That(cut.FindAll("aside.dcc-details dd").Select(d => d.TextContent), Is.EqualTo(new[] { "CP 6501, Switcher", "—", "None named", "—" }));
            Assert.That(cut.FindAll("aside.dcc-details a").Select(a => a.TextContent.Trim()), Is.EqualTo(new[] { "Drive", "Decoder settings", "Edit" }));
            Assert.That(Nav.Uri, Does.Contain("item=switcher"));
        });
    }

    [Test]
    public async Task Named_functions_are_counted_in_the_details() {
        var cut = await RenderAsync();
        Assert.That(cut.FindAll("aside.dcc-details dd")[2].TextContent, Is.EqualTo("2 named of F0 to F28"));
    }

    [Test]
    public async Task Typing_in_search_puts_q_in_the_address() {
        var cut = await RenderAsync();

        cut.Find(".dcc-fsearch input").Input("cn");

        Assert.That(Ids(cut), Is.EqualTo(new[] { "gp9", "cn900" }));
        Assert.That(Nav.Uri, Is.EqualTo(Nav.BaseUri + "roster?q=cn"));
        Assert.That(Nav.History.First().Options.ReplaceHistoryEntry, Is.True, "typing does not fill the history");
    }

    [Test]
    public async Task The_tag_filters_narrow_the_rows() {
        var cut = await RenderAsync();
        Assert.That(cut.FindAll(".dcc-list-filter a").Select(a => a.TextContent.Trim()), Is.EqualTo(new[] { "All", "On the layout", "Diesel", "mainline", "Steam", "yard" }));

        cut.FindAll(".dcc-list-filter a").Single(a => a.TextContent.Trim() == "Diesel").Click();

        Assert.Multiple(() => {
            Assert.That(Ids(cut), Is.EqualTo(new[] { "gp9", "switcher" }));
            Assert.That(Nav.Uri, Is.EqualTo(Nav.BaseUri + "roster?tag=Diesel"));
        });
    }

    [Test]
    public async Task On_the_layout_shows_moving_locos() {
        _control.State = _control.State with { Locos = _control.State.Locos.Select(l => l.Id == "cn900" ? l with { Speed = 20 } : l).ToList() };
        var cut = await RenderAsync("roster?on=1");
        Assert.Multiple(() => {
            Assert.That(Ids(cut), Is.EqualTo(new[] { "cn900" }));
            Assert.That(cut.FindAll(".dcc-list-filter a[aria-current=true]").Single().TextContent.Trim(), Is.EqualTo("On the layout"));
        });
    }

    [Test] // final review of R4a: the filter was taken once, so a loco that started stayed out
    public async Task On_the_layout_follows_a_loco_that_starts() {
        var cut = await RenderAsync("roster?on=1");
        Assert.That(Ids(cut), Is.Empty);

        _control.State = _control.State with { Locos = _control.State.Locos.Select(l => l.Id == "rs3" ? l with { Speed = 20 } : l).ToList() };
        await _control.RaiseAsync(new DCCRailway.Controller.Connections.Events.LocoStateChanged("sim",
            new DCCRailway.Common.Types.DCCAddress(7, DCCRailway.Common.Types.DCCAddressType.Short), 20,
            DCCRailway.Common.Types.DCCDirection.Forward, new Dictionary<int, bool>(), DCCRailway.Controller.Connections.Events.LocoStateSource.Commanded));

        cut.WaitForAssertion(() => Assert.That(Ids(cut), Is.EqualTo(new[] { "rs3" })), TimeSpan.FromSeconds(5));
    }

    [Test]
    public async Task Tag_status_and_sort_come_from_and_go_to_the_address() {
        var cut = await RenderAsync("roster?tag=diesel&sort=address");

        Assert.That(Ids(cut), Is.EqualTo(new[] { "switcher", "gp9" }));
        Assert.That(cut.FindAll(".dcc-list-filter a[aria-current=true]").Single().TextContent.Trim(), Is.EqualTo("Diesel"));

        cut.Find("select[name=status]").Change("Workshop");

        Assert.That(cut.Find(".dcc-section-empty").TextContent, Is.EqualTo("No loco matches."));
        Assert.That(Nav.Uri, Is.EqualTo(Nav.BaseUri + "roster?tag=Diesel&sort=address&status=Workshop"));
    }

    [Test]
    public async Task Add_a_loco_carries_the_roster_back() {
        var cut = await RenderAsync("roster?q=cn");

        Assert.That(cut.Find(".dcc-ptitle a.dcc-b--primary").GetAttribute("href"), Is.EqualTo("add/locos?return=%2Froster%3Fq%3Dcn"));
    }

    [Test]
    public async Task A_two_thousand_loco_roster_renders_only_what_is_in_view() {
        _control.State = FakeControl.SnapshotOf(locos: Enumerable.Range(1, 2000).Select(i => new LocoConfig($"l{i}", i, "sim")).ToList());

        var cut = await RenderAsync();

        // Without a browser to measure, the grid draws its first window of rows: a fraction of the 2,000.
        Assert.That(cut.FindAll("tbody tr").Count, Is.LessThan(200));
    }

    [Test]
    public async Task An_empty_roster_says_how_to_start() {
        _control.State = FakeControl.SnapshotOf();

        var cut = await RenderAsync();

        Assert.That(cut.Find(".dcc-section-empty").TextContent, Is.EqualTo("No locos yet. Add a loco to start the roster."));
    }

    [Test]
    public async Task An_item_event_does_not_re_read_the_page() {
        var cut = await RenderAsync();
        var reads = cut.Instance.Reads;

        await _control.RaiseAsync(new DCCRailway.Controller.Connections.Events.LocoStateChanged("sim",
            new DCCRailway.Common.Types.DCCAddress(42, DCCRailway.Common.Types.DCCAddressType.Short), 10, DCCRailway.Common.Types.DCCDirection.Forward,
            new Dictionary<int, bool>(), DCCRailway.Controller.Connections.Events.LocoStateSource.Commanded));

        Assert.That(cut.Instance.Reads, Is.EqualTo(reads));
    }
}
