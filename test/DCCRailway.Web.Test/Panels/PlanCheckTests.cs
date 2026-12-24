using DCCRailway.Service.Config;
using DCCRailway.Web.Panels;
using static DCCRailway.Web.Test.Panels.PanelFixtures;

namespace DCCRailway.Web.Test.Panels;

/// <summary>What the editor's plan check says about a panel, and what the layout has that no panel shows.</summary>
[TestFixture]
public class PlanCheckTests {
    private static PanelConfig Line(params PieceConfig[] extra) =>
        new("p", 6, 3, [
            new PieceConfig("straight", 0, 1) { Line = "main" }, new PieceConfig("straight", 1, 1) { Line = "main" },
            new PieceConfig("straight", 2, 1) { Line = "main" }, .. extra
        ]);

    private static string[] Texts(PanelConfig p) => [.. PlanCheck.Check(p).Select(x => x.Text)];

    [Test]
    public void A_joined_line_has_no_problems() =>
        Assert.That(PlanCheck.Check(new PanelConfig("p", 3, 3, [
            new PieceConfig("straight", 0, 1) { Line = "main" }, new PieceConfig("straight", 1, 1) { Line = "main" },
            new PieceConfig("straight", 2, 1) { Line = "main" }
        ])), Is.Empty);

    [Test] // R8 final review I1: track run into a turntable was "ends at nothing"
    public void Track_run_into_a_turntable_is_joined() =>
        Assert.That(Texts(Line(new PieceConfig("turntable", 3, 0) { Width = 3, Height = 3, Turntable = "tt" })), Is.Empty);

    [Test]
    public void A_loose_end_is_named_with_its_direction() {
        var problems = PlanCheck.Check(Line());

        Assert.That(problems, Is.EqualTo(new[] { new PlanProblem(2, "a straight at 2,1 ends at nothing to the east") }));
    }

    [Test]
    public void An_arrow_end_and_the_grid_edge_are_not_loose() =>
        Assert.That(Texts(Line(new PieceConfig("end-dot", 3, 1) { Line = "main" })), Is.Empty);

    [Test]
    public void A_link_is_not_a_loose_end() =>
        Assert.That(Texts(Line(new PieceConfig("link", 3, 1) { Line = "main", Panel = "yard" })), Is.Empty, "its far end is on another panel");

    [Test]
    public void A_diagonal_joins_at_the_shared_corner() {
        var p = new PanelConfig("p", 3, 3, [
            new PieceConfig("corner", 1, 1) { Line = "main" },            // west and north-east
            new PieceConfig("straight", 0, 1) { Line = "main" },
            new PieceConfig("corner", 2, 0) { Line = "main", Rotation = 180 } // south-west and east
        ]);

        Assert.That(Texts(p), Is.Empty);
    }

    [Test]
    public void A_turnout_with_no_turnout_is_listed() =>
        Assert.That(Texts(new PanelConfig("p", 1, 1, [new PieceConfig("turnout-left", 0, 0) { Line = "main" }])),
            Is.EqualTo(new[] { "a turnout at 0,0 names no turnout" }));

    [Test]
    public void Track_with_no_line_is_listed() =>
        Assert.That(Texts(new PanelConfig("p", 1, 1, [new PieceConfig("straight", 0, 0)])), Is.EqualTo(new[] { "a straight at 0,0 has no line" }));

    [Test]
    public void Two_track_pieces_in_one_cell_are_listed() {
        var problems = PlanCheck.Check(new PanelConfig("p", 1, 1, [new PieceConfig("straight", 0, 0) { Line = "main" }, new PieceConfig("straight", 0, 0) { Line = "main" }]));

        Assert.That(problems, Is.EqualTo(new[] { new PlanProblem(1, "two track pieces share 0,0") }));
    }

    [Test]
    public void Pieces_outside_the_grid_are_listed() {
        var p = new PanelConfig("p", 4, 2, [new PieceConfig("label", 3, 1) { Text = "1" }, new PieceConfig("text", 3, 0) { Width = 2, Text = "x" },
            new PieceConfig("label", 0, 2) { Text = "2" }]);

        Assert.That(PlanCheck.Check(p), Is.EqualTo(new[] {
            new PlanProblem(1, "piece 2 (text) at 3,0 is outside the 4 × 2 grid"),
            new PlanProblem(2, "piece 3 (label) at 0,2 is outside the 4 × 2 grid")
        }));
    }

    [Test]
    public void Not_placed_lists_items_no_panel_shows_and_counts_the_draft() {
        var other = new PanelConfig("other", 4, 4, [new PieceConfig("turnout-left", 0, 0) { Turnout = "t1" }]);
        var saved = new PanelConfig("mine", 4, 4, [new PieceConfig("straight", 0, 0) { Block = "A" }]);
        var s = Railway([other, saved]);
        var config = s.Config with {
            Signals = [new MastConfig("s1", "uk", []) { Name = "Home" }],
            Routes = [.. s.Config.Routes]
        };
        var draft = saved with { Pieces = [new PieceConfig("route", 1, 1) { Route = "r1" }] }; // the draft no longer shows A

        var notPlaced = PlanCheck.NotPlaced(config, draft, "mine");

        Assert.That(notPlaced, Is.EqualTo(new[] {
            ("turnouts", "t2", "t2"), ("blocks", "A", "A"), ("blocks", "B", "B"), ("signals", "s1", "s1 Home")
        }));
    }

    [Test]
    public void A_turnout_shown_as_a_three_ways_second_is_placed() {
        var saved = new PanelConfig("mine", 4, 4, [new PieceConfig("straight", 0, 0) { Block = "A" }]);
        var config = Railway([saved]).Config;
        var draft = saved with { Pieces = [.. saved.Pieces, new PieceConfig("three-way", 1, 0) { Turnout = "t1", Turnout2 = "t2" }] };

        Assert.That(PlanCheck.NotPlaced(config, draft, "mine").Where(n => n.Kind == "turnouts"), Is.Empty, "t2 is on the 3-way");
    }

    // ---- R9: advice with a fix each

    [Test]
    public void Track_with_no_block_offers_to_paint_one() {
        var advice = PlanCheck.Advice(Line()).Single();

        Assert.That(advice.Index, Is.EqualTo(0));
        Assert.That(advice.Text, Is.EqualTo("The track at 0,1 has no block, so it never shows a train. 2 more pieces of track have none."));
        Assert.That((advice.Fix, advice.Do), Is.EqualTo(("Paint a block onto it", PlanFix.PaintBlocks)));
        var painted = Line() with { Pieces = [.. Line().Pieces.Select(x => x with { Block = "A" })] };
        Assert.That(PlanCheck.Advice(painted), Is.Empty);
    }

    [Test]
    public void An_untied_signal_offers_to_choose_one() {
        var p = new PanelConfig("p", 4, 2, [new PieceConfig("signal", 2, 0), new PieceConfig("signal", 3, 0) { Signal = "s1" }]);

        var advice = PlanCheck.Advice(p).Single();

        Assert.That((advice.Index, advice.Text), Is.EqualTo(((int?)0, "The signal at 2,0 is not tied to a signal yet.")));
        Assert.That((advice.Fix, advice.Do), Is.EqualTo(("Choose one", PlanFix.Pick)));
    }

    [Test]
    public void A_turnout_naming_no_turnout_offers_to_choose_one() {
        var p = Line(new PieceConfig("turnout-left", 3, 1) { Line = "main" });

        var problem = PlanCheck.Check(p).Single(x => x.Text.EndsWith("names no turnout", StringComparison.Ordinal));

        Assert.That(problem.Fix, Is.EqualTo("Choose one"));
    }
}
