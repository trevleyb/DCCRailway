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
        Open(cut);

        Assert.That(cut.Find(".dcc-plan-check h2").TextContent.Trim(), Is.EqualTo("Plan check · 4 things to fix"));
        var items = cut.FindAll(".dcc-plan-check li .dcc-pe-problem").Select(li => li.TextContent.Trim()).ToList();
        Assert.That(items, Is.EqualTo(new[] {
            "a straight at 1,0 ends at nothing to the east", "a straight at 1,0 ends at nothing to the west", "a straight at 1,0 has no line",
            "The track at 0,1 has no block, so it never shows a train. 4 more pieces of track have none."
        }));
        Assert.That(cut.FindAll(".dcc-plan-check li button").Select(b => b.TextContent.Trim()),
            Is.EqualTo(new[] { "Show it", "Show it", "Show it", "Paint a block onto it" }));

        Act(() => cut.FindAll(".dcc-plan-check li button")[2].Click());

        Assert.That(PickedTitle(cut), Is.EqualTo("Straight at 1,0"));
    }

    [Test]
    public async Task Nothing_to_fix_when_clean() {
        Panels = [Yard with { Pieces = [.. Yard.Pieces.Select(p => p with { Block = "A" })] }, Loft];
        var cut = await RenderAsync("panels/yard");
        Open(cut);

        Assert.That(cut.Find(".dcc-plan-check p").TextContent.Trim(), Is.EqualTo("Nothing to fix."));
        Assert.That(cut.FindAll(".dcc-plan-check li"), Is.Empty);
    }

    [Test]
    public async Task Paint_a_block_onto_it_chooses_paint_blocks() {
        var cut = await RenderAsync("panels/yard");
        Open(cut);

        Act(() => cut.FindAll(".dcc-plan-check li button").Single(b => b.TextContent.Trim() == "Paint a block onto it").Click());

        Assert.That(cut.Find("[role=toolbar][aria-label=Tools] button[aria-pressed=true]").TextContent.Trim(), Is.EqualTo("Paint blocks"));
        Assert.That(HasField(cut, "Paint with block"), Is.True);
    }

    private void Open(IRenderedComponent<DCCRailway.Web.Pages.PanelItem> cut) => Act(() => cut.Find(".dcc-plan-check h2 button").Click());

    [Test] // 2026-12-26: it starts folded away, with the count and an amber lamp showing; opened is kept on this device
    public async Task The_plan_check_starts_folded_and_opened_is_kept() {
        var cut = await RenderAsync("panels/yard");
        var fold = cut.Find(".dcc-plan-check h2 button");
        Assert.Multiple(() => {
            Assert.That(fold.GetAttribute("aria-expanded"), Is.EqualTo("false"));
            Assert.That(cut.FindAll(".dcc-plan-check li"), Is.Empty);
            Assert.That(cut.Find(".dcc-plan-check h2").TextContent.Trim(), Does.StartWith("Plan check · "), "the count shows");
            Assert.That(cut.FindAll(".dcc-plan-check h2 .dcc-lamp--warn"), Has.Count.EqualTo(1), "and a lamp says there is something to fix");
        });

        Act(() => fold.Click());

        Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-plan-check li"), Is.Not.Empty);
            Assert.That(cut.Find(".dcc-plan-check h2 button").GetAttribute("aria-expanded"), Is.EqualTo("true"));
            Assert.That(Device.Values[DCCRailway.Web.Editing.PlanCheckList.FoldedKey], Is.EqualTo("open"));
        });
    }

    [Test]
    public async Task Opened_before_it_opens_open() {
        Device.Values[DCCRailway.Web.Editing.PlanCheckList.FoldedKey] = "open";
        var cut = await RenderAsync("panels/yard");

        Assert.That(cut.FindAll(".dcc-plan-check li"), Is.Not.Empty);
        Act(() => cut.Find(".dcc-plan-check h2 button").Click());
        Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-plan-check li"), Is.Empty);
            Assert.That(Device.Values.ContainsKey(DCCRailway.Web.Editing.PlanCheckList.FoldedKey), Is.False);
        });
    }
}
