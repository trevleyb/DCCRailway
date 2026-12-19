using Bunit;
using DCCRailway.Service.Config;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;

namespace DCCRailway.Web.Test.Panels;

/// <summary>The plan check on the editor's page: advice that names its pieces, each a way to select the piece.</summary>
[TestFixture]
public class PlanCheckListTests : PanelEditorFixture {
    [Test]
    public async Task The_plan_check_lists_problems_and_a_tap_selects_the_piece() {
        Panels = [Yard with { Pieces = [.. Yard.Pieces, new PieceConfig("straight", 1, 0)] }, Loft];
        var cut = await RenderAsync("panels/yard");

        var items = cut.FindAll(".dcc-plan-check li").Select(li => li.TextContent.Trim()).ToList();
        Assert.That(items, Is.EqualTo(new[] {
            "a straight at 1,0 ends at nothing to the east", "a straight at 1,0 ends at nothing to the west", "a straight at 1,0 has no line"
        }));

        Act(() => cut.FindAll(".dcc-plan-check li button")[2].Click());

        Assert.That(cut.Find(".dcc-piece-fields h2").TextContent.Trim(), Is.EqualTo("Straight at 1,0"));
    }

    [Test]
    public async Task Nothing_to_fix_when_clean() {
        var cut = await RenderAsync("panels/yard");

        Assert.That(cut.Find(".dcc-plan-check p").TextContent.Trim(), Is.EqualTo("Nothing to fix."));
        Assert.That(cut.FindAll(".dcc-plan-check li"), Is.Empty);
    }
}
