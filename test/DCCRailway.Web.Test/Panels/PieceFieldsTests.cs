using Bunit;
using DCCRailway.Service.Config;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;

namespace DCCRailway.Web.Test.Panels;

/// <summary>The selected piece's fields for the final piece types: a corner's Angled or Curved, a slip's two turnouts.</summary>
[TestFixture]
public class PieceFieldsTests : PanelEditorFixture {
    [Test]
    public async Task A_corner_swaps_to_curved_and_back() {
        Panels = [Yard with { Pieces = [new PieceConfig("corner", 0, 0) { Line = "main" }] }, Loft];
        var cut = await RenderAsync("panels/yard");
        Press(cut, 0, 0);

        Act(() => Segment(cut, "Curved").Change(true));
        Assert.That(cut.Find(".dcc-piece-fields h2").TextContent.Trim(), Is.EqualTo("Curve at 0,0"));
        Act(() => Segment(cut, "Angled").Change(true));

        await SaveAsync(cut);
        Assert.That(Sent().Pieces.Single() is { Type: "corner", Line: "main" });
    }

    [Test]
    public async Task A_slip_has_a_second_turnout_and_double() {
        Panels = [Yard with { Pieces = [new PieceConfig("slip", 1, 1) { Line = "main", Turnout = "t1" }] }, Loft];
        var cut = await RenderAsync("panels/yard");
        Press(cut, 1, 1);

        Assert.Multiple(() => {
            Assert.That(HasField(cut, "First turnout"));
            Assert.That(HasField(cut, "Second turnout"));
            Assert.That(cut.FindAll(".dcc-piece-fields label").Select(l => l.TextContent.Trim()), Does.Contain("Double slip").And.Contain("Flipped"));
            Assert.That(cut.FindAll(".dcc-piece-fields [role=radiogroup]"), Is.Empty, "only a corner or curve has Angled or Curved");
        });
    }

    [Test]
    public async Task Plain_track_is_not_flipped() {
        var cut = await RenderAsync("panels/yard");
        Press(cut, 1, 1);
        Assert.That(cut.FindAll(".dcc-piece-fields label").Select(l => l.TextContent.Trim()), Does.Not.Contain("Flipped"));
    }

    [Test]
    public void Every_type_has_a_name() =>
        Assert.That(PieceTypes.All.Select(DCCRailway.Web.Editing.PieceFields.Name), Is.EquivalentTo(new[] {
            "Straight", "Diagonal", "Corner", "Curve", "Crossing", "Tunnel mouth", "Bridge", "End (T)", "End (dot)", "To a panel", "Left turnout",
            "Right turnout", "Wye", "3-way turnout", "Slip", "Route", "Switch", "Button", "Light", "Signal", "Turntable", "Tree", "Building", "Platform", "Water", "Text"
        }));

    private static AngleSharp.Dom.IElement Segment(IRenderedComponent<DCCRailway.Web.Pages.PanelItem> cut, string text) =>
        cut.FindAll(".dcc-piece-fields .dcc-seg label").Single(l => l.TextContent.Trim() == text).QuerySelector("input")!;
}
