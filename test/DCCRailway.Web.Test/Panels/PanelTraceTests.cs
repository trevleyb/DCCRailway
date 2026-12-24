using Bunit;
using DCCRailway.Service.Config;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;

namespace DCCRailway.Web.Test.Panels;

/// <summary>Trace a route in the editor (§10): pick where it starts and where it ends; the way is drawn, with what it sets.</summary>
public class PanelTraceTests : PanelEditorFixture {
    /// <summary>The yard's run with a left turnout at 1,1 tied to t1, and a straight at 0,0 joined to nothing.</summary>
    private static readonly PanelConfig Traced = Yard with {
        Pieces = [
            new PieceConfig("straight", 0, 1) { Line = "main", Block = "A" }, new PieceConfig("turnout-left", 1, 1) { Line = "main", Turnout = "t1" },
            new PieceConfig("straight", 2, 1) { Line = "main" }, new PieceConfig("straight", 3, 1) { Line = "main", Block = "B" },
            new PieceConfig("straight", 0, 0) { Line = "main" }
        ]
    };

    [Test]
    public async Task Two_presses_trace_and_offer_a_route() {
        Panels = [Traced, Loft];
        var cut = await RenderAsync("panels/yard");
        Tool(cut, "Trace a route");

        Press(cut, 0, 1);
        Assert.That(cut.Find(".dcc-pe-tracebar").TextContent.Trim(), Is.EqualTo("Starts at block A. Pick where it ends."));
        Assert.That(cut.Find(".dcc-pe-trace-from").GetAttribute("style"), Does.Contain("left: 0px; top: 40px"));
        Press(cut, 3, 1);

        var bar = cut.Find(".dcc-pe-tracebar");
        Assert.That(bar.QuerySelector("p")!.TextContent.Trim(), Is.EqualTo("From block A to block B: sets t1 closed."));
        Assert.That(bar.QuerySelector("a.dcc-b--primary")!.GetAttribute("href"), Is.EqualTo("/add/routes?panel=yard&from=0&to=3"));
        Assert.That(bar.QuerySelector("a.dcc-b--primary")!.TextContent.Trim(), Is.EqualTo("Make it a route"));
        Assert.That(cut.FindAll(".dcc-editor-art .dcc-panel-trace"), Is.Not.Empty, "the way is drawn");
        Assert.That(Control.Calls.Any(c => c.Method == "EditAsync"), Is.False, "tracing changes nothing");
    }

    [Test]
    public async Task No_way_through_says_so() {
        Panels = [Traced, Loft];
        var cut = await RenderAsync("panels/yard");
        Tool(cut, "Trace a route");

        Press(cut, 0, 0);
        Press(cut, 3, 1);

        Assert.That(cut.Find(".dcc-pe-tracebar p").TextContent.Trim(), Is.EqualTo("No way through from there to there."));
        Assert.That(cut.FindAll(".dcc-pe-tracebar a"), Is.Empty);
    }

    [Test]
    public async Task Pressing_off_the_track_says_so() {
        Panels = [Traced, Loft];
        var cut = await RenderAsync("panels/yard");
        Tool(cut, "Trace a route");

        Press(cut, 2, 2);

        Assert.That(cut.Find(".dcc-pe-hint").TextContent.Trim(), Is.EqualTo("Pick a piece of track."));
    }

    [Test] // review 5: the route link names saved pieces only
    public async Task Make_it_a_route_waits_for_the_drawing_to_be_saved() {
        Panels = [Traced, Loft];
        var cut = await RenderAsync("panels/yard");
        Control.EditReply = new DCCRailway.Service.Config.EditResult(false, ["no"], []);
        Tool(cut, "Draw track");
        Drag(cut, (2, 0), (3, 0));
        Tool(cut, "Trace a route");

        Press(cut, 0, 1);
        Press(cut, 3, 1);

        Assert.That(cut.FindAll(".dcc-pe-tracebar a"), Is.Empty);
        Assert.That(cut.Find(".dcc-pe-tracebar").TextContent, Does.Contain("Once the panel is saved"));
    }

    [Test] // review 5: Undo clears a trace whose pieces may have moved
    public async Task Undo_clears_the_trace() {
        Panels = [Traced, Loft];
        var cut = await RenderAsync("panels/yard");
        Tool(cut, "Draw track");
        Drag(cut, (2, 0), (3, 0));
        Tool(cut, "Trace a route");
        Press(cut, 0, 1);

        Click(cut, "Undo");

        Assert.That(cut.Find(".dcc-pe-tracebar p").TextContent.Trim(), Is.EqualTo("Pick where the route starts."));
    }
}
