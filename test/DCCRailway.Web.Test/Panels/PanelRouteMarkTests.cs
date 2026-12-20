using AngleSharp.Dom;
using Bunit;
using DCCRailway.Client;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Web.Components.Panels;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Radzen;
using static DCCRailway.Web.Test.Panels.PanelFixtures;

namespace DCCRailway.Web.Test.Panels;

/// <summary>A set route marked along its track on the panel, and the panel's pick mode and traced preview.</summary>
[TestFixture]
public class PanelRouteMarkTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private static readonly PanelConfig Main = RouteMarksTests.Main(); // r1 (t1 normal, t2 thrown) runs A → t1 → 3 → t2 → B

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
    public void A_set_route_is_marked_along_its_plain_track() {
        var cut = Render();

        Assert.Multiple(() => {
            Assert.That(Piece(cut, 3).QuerySelectorAll(".dcc-panel-route"), Has.Length.EqualTo(2), "between t1 and t2");
            Assert.That(Piece(cut, 0).QuerySelectorAll(".dcc-panel-route"), Has.Length.EqualTo(2), "A, back to its end");
            Assert.That(Piece(cut, 8).QuerySelectorAll(".dcc-panel-route"), Has.Length.EqualTo(2), "B");
            Assert.That(Piece(cut, 5).QuerySelectorAll(".dcc-panel-route"), Is.Empty, "not D");
            Assert.That(Piece(cut, 10).QuerySelectorAll(".dcc-panel-route"), Is.Empty, "not C");
        });
    }

    [Test]
    public async Task The_mark_goes_when_the_route_is_unset() {
        var cut = Render();
        Assert.That(Piece(cut, 3).QuerySelectorAll(".dcc-panel-route"), Is.Not.Empty);

        _control.State = _control.State with { Routes = [new RouteSnapshot("r1", null, RouteState.Inactive)] };
        await _control.RaiseAsync(new RouteStateChanged("r1", RouteState.Inactive));

        cut.WaitForAssertion(() => Assert.That(Piece(cut, 3).QuerySelectorAll(".dcc-panel-route"), Is.Empty), Wait);
    }

    [Test]
    public void A_draft_marks_only_its_turnouts() {
        var draft = Main with { Pieces = [.. Main.Pieces, new PieceConfig("straight", 0, 3)] }; // not the saved panel, piece for piece
        var cut = _ctx.Render<PanelView>(p => p.Add(c => c.Panel, draft).AddCascadingValue(_session.State!));

        Assert.Multiple(() => {
            Assert.That(Piece(cut, 3).QuerySelectorAll(".dcc-panel-route"), Is.Empty, "a draft's pieces may not be the saved panel's");
            Assert.That(Piece(cut, 2).QuerySelectorAll(".dcc-panel-route"), Is.Not.Empty);
        });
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
            Assert.That(Piece(cut, 3).QuerySelectorAll(".dcc-panel-trace"), Has.Length.EqualTo(2));
            Assert.That(Piece(cut, 5).QuerySelectorAll(".dcc-panel-trace"), Is.Empty);
        });
    }
}
