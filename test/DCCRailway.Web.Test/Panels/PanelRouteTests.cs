using AngleSharp.Dom;
using Bunit;
using DCCRailway.Client;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Web.Components.Panels;
using DCCRailway.Web.Panels;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Radzen;
using static DCCRailway.Web.Test.Panels.PanelFixtures;

namespace DCCRailway.Web.Test.Panels;

/// <summary>A set route on the panel (shown by its turnouts, never by colour), the panel's pick mode and its traced preview.</summary>
[TestFixture]
public class PanelRouteTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    // r1 (t1 normal, t2 thrown) runs A → t1 → 3 → t2 → B; piece 11 is r1's button.
    private static readonly PanelConfig Main = RoutePanel();

    private static readonly PanelConfig WithButton = Main with { Id = "main", Pieces = [.. Main.Pieces, new PieceConfig("route", 0, 3) { Route = "r1" }] };

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession _session = null!;

    [SetUp]
    public async Task SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _control = new FakeControl(Railway([Main]));
        _session = await Sessions.ReadyAsync(_ctx, _control);
    }

    [TearDown]
    public async Task TearDown() {
        await _session.DisposeAsync();
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    private IRenderedComponent<PanelView> Render(Action<ComponentParameterCollectionBuilder<PanelView>>? more = null) =>
        _ctx.Render<PanelView>(p => {
            p.Add(c => c.Panel, Main).AddCascadingValue(_session.State!);
            more?.Invoke(p);
        });

    private static IElement Piece(IRenderedComponent<PanelView> cut, int index) => cut.Find($"[data-piece='{index}']");

    [Test]
    public void A_set_route_draws_no_route_line() => Assert.That(Render().FindAll(".dcc-panel-route"), Is.Empty);

    [Test]
    public void A_set_route_colours_no_leg() {
        _control.State = Railway([Main], new DisplayConfig { RouteStyle = "fill", RouteColor = "#FF9300" });
        var cut = Render();
        Assert.That(cut.FindAll(".dcc-panel-leg").Select(l => l.GetAttribute("stroke")), Has.None.EqualTo("#FF9300"));
    }

    [Test]
    public void A_set_routes_button_is_soft_and_accent_edged() {
        _control.State = Railway([WithButton]);
        var rect = _ctx.Render<PanelView>(p => p.Add(c => c.Panel, WithButton).AddCascadingValue(_session.State!)).Find("[data-piece='11'] rect");
        Assert.That((rect.GetAttribute("stroke"), rect.GetAttribute("stroke-width"), rect.GetAttribute("fill")), Is.EqualTo(("var(--dcc-accent-edge)", "1.5", "var(--dcc-soft)")));
    }

    [Test]
    public void A_long_route_name_fits_its_cell_so_neighbours_do_not_overlap() {
        var panel = Main with { Id = "main", Pieces = [.. Main.Pieces, new PieceConfig("route", 0, 3) { Route = "A-to-B" }] };
        _control.State = Railway([panel], route: RouteState.Inactive);
        var button = _ctx.Render<PanelView>(p => p.Add(c => c.Panel, panel).AddCascadingValue(_session.State!)).Find("[data-piece='11']");
        var width = double.Parse(button.QuerySelector("rect")!.GetAttribute("width")!, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Multiple(() => {
            Assert.That(width, Is.LessThanOrEqualTo(46), "R11: a pill no wider than its one cell");
            Assert.That(button.QuerySelector("text")!.TextContent, Is.EqualTo("A-t…"), "cut only past the cell");
        });
    }

    [Test]
    public void A_route_name_that_fits_its_piece_is_shown_whole() {
        var panel = Main with { Id = "main", Pieces = [.. Main.Pieces, new PieceConfig("route", 0, 3) { Route = "A-to-B", Width = 2 }] };
        _control.State = Railway([panel], route: RouteState.Inactive);
        var button = _ctx.Render<PanelView>(p => p.Add(c => c.Panel, panel).AddCascadingValue(_session.State!)).Find("[data-piece='11']");
        Assert.That(button.QuerySelector("text")!.TextContent, Is.EqualTo("A-to-B"), "R11: the concept's pills say the whole name");
    }

    [Test]
    public void A_route_not_set_is_a_plain_button() {
        _control.State = Railway([WithButton], route: RouteState.Inactive);
        var rect = _ctx.Render<PanelView>(p => p.Add(c => c.Panel, WithButton).AddCascadingValue(_session.State!)).Find("[data-piece='11'] rect");
        Assert.That((rect.GetAttribute("stroke"), rect.GetAttribute("fill")), Is.EqualTo(("var(--dcc-btn-edge)", "var(--dcc-panel)")), "R11: a white pill, as the concept's");
    }

    [Test]
    public void In_pick_mode_a_tap_reports_the_piece_and_throws_nothing() {
        var picked = new List<int>();
        var cut = Render(p => p.Add(c => c.OnPiece, (int i) => picked.Add(i)));

        Piece(cut, 2).Click();
        Piece(cut, 3).Click();

        Assert.Multiple(() => {
            Assert.That(picked, Is.EqualTo(new[] { 2, 3 }));
            Assert.That(_control.Calls.Where(c => c.Method == "SetTurnoutAsync"), Is.Empty);
            Assert.That(Piece(cut, 2).GetAttribute("role"), Is.EqualTo("button"));
            Assert.That(Piece(cut, 3).GetAttribute("aria-label"), Does.StartWith("Pick "));
        });
    }

    [Test]
    public void While_picking_or_previewing_nothing_on_the_drawing_acts_on_the_railway() {
        var withControls = Main with { Pieces = [.. Main.Pieces,
            new PieceConfig("route", 0, 3) { Route = "r1" }, new PieceConfig("turnout-button", 1, 3) { Turnout = "t1" }] };
        var picking = _ctx.Render<PanelView>(p => p.Add(c => c.Panel, withControls).Add(c => c.OnPiece, (int _) => { }).AddCascadingValue(_session.State!));
        var previewing = _ctx.Render<PanelView>(p => p.Add(c => c.Panel, withControls)
            .Add(c => c.Traced, new Dictionary<int, IReadOnlySet<int>> { [3] = new HashSet<int> { 2, 6 } }).AddCascadingValue(_session.State!));

        foreach (var cut in new[] { picking, previewing }) {
            foreach (var piece in cut.FindAll("[data-piece='11'], [data-piece='12']")) piece.Click();
            Piece(cut, 4).Click(); // the turnout t2 itself
        }

        Assert.Multiple(() => {
            Assert.That(_control.Calls.Where(c => c.Method is "SetRouteAsync" or "SetTurnoutAsync"), Is.Empty);
            Assert.That(previewing.FindAll("[data-piece='11'], [data-piece='12']").All(e => e.GetAttribute("role") != "button"), Is.True);
            Assert.That(Piece(previewing, 4).GetAttribute("role"), Is.Not.EqualTo("button"));
        });
    }

    [Test]
    public void Traced_legs_are_drawn() {
        var cut = Render(p => p.Add(c => c.Traced, new Dictionary<int, IReadOnlySet<int>> { [3] = new HashSet<int> { 2, 6 } }));

        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-panel-trace[data-trace='3']").GetAttribute("d"), Is.EqualTo("M144 72 L168 72 L192 72"), "one path, leg to leg");
            Assert.That(cut.FindAll(".dcc-panel-trace[data-trace='5']"), Is.Empty);
        });
    }
}
