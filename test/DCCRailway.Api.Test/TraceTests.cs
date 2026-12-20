using DCCRailway.Service.Config;
using DCCRailway.Service.Topology;
using static DCCRailway.Api.Test.TopologyTests;

namespace DCCRailway.Api.Test;

/// <summary>Tracing a path between two track pieces, as the turnouts a route must set.</summary>
public class TraceTests {
    // Row 1: 0 straight, 1 left turnout t1 (toe west, through east, diverging north-east), 2 straight.
    // Row 0: 3 a corner taking the diverging leg east, 4 straight.
    private static PanelConfig Junction(string? turnout = "t1") => Panel("p",
        S(0, 1), new PieceConfig("turnout-left", 1, 1) { Turnout = turnout }, S(2, 1),
        new PieceConfig("corner", 2, 0) { Rotation = 180 }, S(3, 0));

    private static TrackPlace At(int piece, string panel = "p") => new(panel, piece);
    private static string Positions(TracedPath path) => string.Join(" ", path.Turnouts.Select(t => $"{t.Turnout}:{t.Position}"));

    [Test]
    public void A_straight_run_needs_no_turnouts() {
        var paths = TrackTopology.Of(Layout(Panel("p", S(0, 0), S(1, 0), S(2, 0)))).Trace(At(0), At(2));

        Assert.That(paths, Has.Count.EqualTo(1));
        Assert.Multiple(() => {
            Assert.That(paths[0].Steps.Select(s => s.Place.Piece), Is.EqualTo(new[] { 0, 1, 2 }));
            Assert.That(paths[0].Steps.Select(s => (s.From, s.To)), Is.EqualTo(new (int?, int?)[] { (null, 2), (6, 2), (6, null) }));
            Assert.That(paths[0].Turnouts, Is.Empty);
            Assert.That(paths[0].Problems, Is.Empty);
        });
    }

    [Test]
    public void Through_a_turnout_from_its_toe_sets_it() {
        var t = TrackTopology.Of(Layout(Junction()));

        Assert.Multiple(() => {
            Assert.That(t.Trace(At(0), At(2)).Select(Positions), Is.EqualTo(new[] { "t1:normal" }));
            Assert.That(t.Trace(At(0), At(4)).Select(Positions), Is.EqualTo(new[] { "t1:thrown" }));
        });
    }

    [Test]
    public void Into_a_turnout_from_its_diverging_leg_sets_it_thrown() =>
        Assert.That(TrackTopology.Of(Layout(Junction())).Trace(At(4), At(0)).Select(Positions), Is.EqualTo(new[] { "t1:thrown" }));

    [Test]
    public void Through_to_diverging_is_never_a_path() =>
        Assert.That(TrackTopology.Of(Layout(Junction())).Trace(At(2), At(4)), Is.Empty);

    [Test]
    public void Ending_on_a_turnout_sets_it_by_the_leg_entered() {
        var t = TrackTopology.Of(Layout(Junction()));

        Assert.Multiple(() => {
            Assert.That(t.Trace(At(4), At(1)).Select(Positions), Is.EqualTo(new[] { "t1:thrown" }));
            Assert.That(t.Trace(At(0), At(1)).Select(Positions), Is.EqualTo(new[] { "" }), "entered at its toe: either way");
        });
    }

    [Test]
    public void Paths_come_shortest_first_and_at_most_as_many_as_asked() {
        // a passing loop: t1 at (1,1) and t2 at (5,1) (toe east), the main along row 1 and the loop along row 0
        var t = TrackTopology.Of(Layout(Panel("p",
            S(0, 1), new PieceConfig("turnout-left", 1, 1) { Turnout = "t1" }, S(2, 1), S(3, 1), S(4, 1),
            new PieceConfig("turnout-right", 5, 1) { Turnout = "t2", Rotation = 180 }, S(6, 1),
            new PieceConfig("corner", 2, 0) { Rotation = 180 }, S(3, 0), new PieceConfig("corner", 4, 0) { Rotation = 225 })));

        var paths = t.Trace(At(0), At(6));

        Assert.Multiple(() => {
            Assert.That(paths.Select(Positions), Is.EquivalentTo(new[] { "t1:normal t2:normal", "t1:thrown t2:thrown" }));
            Assert.That(paths.Select(p => p.Steps.Count), Is.Ordered);
            Assert.That(t.Trace(At(0), At(6), most: 1), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void A_path_needing_one_turnout_both_ways_is_not_offered() {
        // one turnout id drawn as two pieces (a crossover's pair): a path through the first normal and the second thrown is dropped
        var t = TrackTopology.Of(Layout(Panel("p",
            S(0, 1), new PieceConfig("turnout-left", 1, 1) { Turnout = "t1" }, S(2, 1),
            new PieceConfig("turnout-left", 3, 1) { Turnout = "t1" }, S(4, 1),
            new PieceConfig("corner", 4, 0) { Rotation = 180 })));

        Assert.Multiple(() => {
            Assert.That(t.Trace(At(0), At(4)).Select(Positions), Is.EqualTo(new[] { "t1:normal" }));
            Assert.That(t.Trace(At(0), At(5)), Is.Empty);
        });
    }

    [Test]
    public void A_path_through_an_unnamed_turnout_says_so() {
        var paths = TrackTopology.Of(Layout(Junction(turnout: null))).Trace(At(0), At(4));

        Assert.That(paths, Has.Count.EqualTo(1));
        Assert.Multiple(() => {
            Assert.That(paths[0].Turnouts, Is.Empty);
            Assert.That(paths[0].Problems, Is.EqualTo(new[] { "passes a turnout piece with no turnout (panel 'p', piece 2)" }));
        });
    }

    [Test]
    public void Blocks_are_listed_in_travel_order_once() {
        var t = TrackTopology.Of(Layout(Panel("p", S(0, 0) with { Block = "B" }, S(1, 0) with { Block = "B" }, S(2, 0), S(3, 0) with { Block = "A" })));

        Assert.That(t.Trace(At(0), At(3)).Single().Blocks, Is.EqualTo(new[] { "B", "A" }));
    }

    [Test]
    public void No_path_gives_none() {
        var t = TrackTopology.Of(Layout(Panel("p", S(0, 0), S(5, 5))));

        Assert.Multiple(() => {
            Assert.That(t.Trace(At(0), At(1)), Is.Empty);
            Assert.That(t.Trace(At(0), At(9)), Is.Empty, "no such piece");
            Assert.That(t.Trace(At(0), new TrackPlace("gone", 0)), Is.Empty);
        });
    }

    [Test]
    public void The_start_is_the_end() =>
        Assert.That(TrackTopology.Of(Layout(Junction())).Trace(At(2), At(2)).Single().Steps, Is.EqualTo(new[] { new TraceStep(At(2), null, null) }));

    [Test]
    public void A_path_crosses_linked_panels() {
        var t = TrackTopology.Of(Layout(
            Panel("a", S(0, 0), new PieceConfig("link", 1, 0) { Panel = "b" }),
            Panel("b", new PieceConfig("link", 0, 3) { Panel = "a" }, S(1, 3), S(2, 3))));

        Assert.That(t.Trace(At(0, "a"), At(2, "b")).Single().Steps.Select(s => s.Place),
            Is.EqualTo(new[] { At(0, "a"), At(1, "b"), At(2, "b") }));
    }
}
