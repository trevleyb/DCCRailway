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
        cut.FindAll(".dcc-grid-item-id").Select(e => e.TextContent.Trim()).ToList();

    [Test]
    public async Task The_roster_lists_the_locos_with_road_and_number() {
        var cut = await RenderAsync();

        Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Roster"));
        Assert.That(Ids(cut), Is.EqualTo(new[] { "gp9", "cn900", "rs3", "switcher" }), "by name, else id");
        var gp9 = cut.FindAll("tr").First(r => r.TextContent.Contains("gp9"));
        Assert.That(gp9.TextContent, Does.Contain("GP9").And.Contain("CN 4204").And.Contain("3204").And.Contain("long").And.Contain("In service"));
        Assert.That(gp9.QuerySelectorAll(".dcc-tag").Select(t => t.TextContent.Trim()), Is.EqualTo(new[] { "Diesel", "mainline" }));
        Assert.That(gp9.QuerySelector("a.dcc-grid-item")!.GetAttribute("href"), Is.EqualTo("roster/gp9?return=%2Froster"));
    }

    [Test]
    public async Task Typing_in_search_puts_q_in_the_address() {
        var cut = await RenderAsync();

        cut.Find("input[type=search]").Input("cn");

        Assert.That(Ids(cut), Is.EqualTo(new[] { "gp9", "cn900" }));
        Assert.That(Nav.Uri, Is.EqualTo(Nav.BaseUri + "roster?q=cn"));
        Assert.That(Nav.History.First().Options.ReplaceHistoryEntry, Is.True, "typing does not fill the history");
    }

    [Test]
    public async Task Tag_status_and_sort_come_from_and_go_to_the_address() {
        var cut = await RenderAsync("roster?tag=diesel&sort=address");

        Assert.That(Ids(cut), Is.EqualTo(new[] { "switcher", "gp9" }));
        Assert.That(cut.Find("select[name=tag]").GetAttribute("value") ?? cut.Find("select[name=tag] option[selected]").GetAttribute("value"), Is.EqualTo("Diesel"));

        cut.Find("select[name=status]").Change("Workshop");

        Assert.That(cut.Find(".dcc-section-empty").TextContent, Is.EqualTo("No loco matches."));
        Assert.That(Nav.Uri, Is.EqualTo(Nav.BaseUri + "roster?tag=Diesel&sort=address&status=Workshop"));
    }

    [Test]
    public async Task Add_a_loco_carries_the_roster_back() {
        var cut = await RenderAsync("roster?q=cn");

        Assert.That(cut.Find("a.dcc-button").GetAttribute("href"), Is.EqualTo("add/locos?return=%2Froster%3Fq%3Dcn"));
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
