using DCCRailway.Service.Config;
using DCCRailway.Service.Topology;
using static DCCRailway.Api.Test.TopologyTests;

namespace DCCRailway.Api.Test;

/// <summary>Where a signal drawn on a panel stands, and what it protects: the block ahead, a facing turnout's two ways, the next signals.</summary>
public class SignalProtectsTests {
    private static TrackPlace At(int piece, string panel = "p") => new(panel, piece);
    private static PieceConfig Sig(string id, int col, int row, int rotation) => new("signal", col, row) { Signal = id, Rotation = rotation };
    private static PieceConfig B(int col, int row, string block) => S(col, row) with { Block = block };

    // Row 1 runs east: pieces 0-1 block A, 2-3 block B; s1 below piece 1 (right of eastbound travel).
    private static PanelConfig Line(params PieceConfig[] more) => Panel("p", [B(0, 1, "A"), B(1, 1, "A"), B(2, 1, "B"), B(3, 1, "B"), Sig("s1", 1, 2, 90), .. more]);

    // Row 1: 0 block A, 1 left turnout t1 (toe west, through east, diverging north-east), 2 block B; row 0: 3 corner, 4 block C.
    private static PanelConfig Junction(params PieceConfig[] more) => Panel("p", [
        B(0, 1, "A"), new PieceConfig("turnout-left", 1, 1) { Turnout = "t1" }, B(2, 1, "B"),
        new PieceConfig("corner", 2, 0) { Rotation = 180 }, B(3, 0, "C"), Sig("s1", 0, 2, 90), .. more]);

    [Test]
    public void A_signal_beside_the_track_stands_on_it_and_faces_its_way() =>
        Assert.That(TrackTopology.Of(Layout(Line())).Placements("s1"), Is.EqualTo(new[] { new SignalPlace(At(4), At(1), 2) }));

    [Test]
    public void A_block_signal_protects_the_next_block_and_finds_the_next_signal() {
        var p = TrackTopology.Of(Layout(Line(B(4, 1, "C"), Sig("s2", 3, 2, 90), Sig("w", 2, 0, 270)))).Protects("s1");

        Assert.Multiple(() => {
            Assert.That((p.Next, p.NextSignal, p.IsTurnout), Is.EqualTo(("B", "s2", false)));
            Assert.That(p.Problems, Is.Empty);
        });
    }

    [Test]
    public void A_signal_at_a_facing_turnout_protects_both_ways() {
        var p = TrackTopology.Of(Layout(Junction(Sig("sb", 2, 2, 90), Sig("sc", 3, 1, 90)))).Protects("s1");

        Assert.Multiple(() => {
            Assert.That((p.Turnout, p.Next, p.Diverging), Is.EqualTo(("t1", "B", "C")));
            Assert.That((p.NextSignal, p.DivSignal), Is.EqualTo(("sb", "sc")));
            Assert.That(p.Problems, Is.Empty);
        });
    }

    [Test]
    public void A_signal_in_the_track_cell_stands_there() =>
        Assert.That(TrackTopology.Of(Layout(Panel("p", B(0, 1, "A"), B(1, 1, "A"), Sig("s1", 1, 1, 90)))).Placements("s1").Single().Track, Is.EqualTo(At(1)));

    [Test]
    public void Beside_track_that_runs_the_other_way_it_stands_nowhere() {
        var t = TrackTopology.Of(Layout(Panel("p", B(0, 1, "A"), B(1, 1, "A"), B(2, 1, "B"), Sig("s1", 1, 2, 0))));

        Assert.Multiple(() => {
            Assert.That(t.Placements("s1").Single().Track, Is.Null);
            Assert.That(t.Protects("s1").Problems, Is.EqualTo(new[] { "the track beside it does not run the way it faces" }));
            Assert.That(t.Protects("s1").Next, Is.Null);
        });
    }

    [Test]
    public void Track_that_ends_first_protects_nothing() {
        var p = TrackTopology.Of(Layout(Panel("p", B(0, 1, "A"), S(1, 1), Sig("s1", 0, 2, 90)))).Protects("s1");

        Assert.Multiple(() => {
            Assert.That(p.Next, Is.Null);
            Assert.That(p.Problems, Is.EqualTo(new[] { "the track ends before any block" }));
        });
    }

    [Test, Timeout(2000)]
    public void No_next_signal_on_a_loop_is_not_found() {
        // Eight corners in a ring, each turning eastbound travel 45° left; the first four are block A, the rest block B.
        (int Col, int Row, int Rot, string Block)[] ring = [(2, 3, 0, "A"), (3, 2, 315, "A"), (3, 1, 270, "A"), (2, 0, 225, "A"),
                                                            (1, 0, 180, "B"), (0, 1, 135, "B"), (0, 2, 90, "B"), (1, 3, 45, "B")];
        var pieces = ring.Select(r => new PieceConfig("corner", r.Col, r.Row) { Rotation = r.Rot == 0 ? null : r.Rot, Block = r.Block }).ToList();
        var p = TrackTopology.Of(Layout(Panel("p", [.. pieces, Sig("s1", 2, 0, 270)]))).Protects("s1"); // on A's last piece, facing west

        Assert.Multiple(() => {
            Assert.That(p.Next, Is.EqualTo("B"));
            Assert.That(p.NextSignal, Is.Null);
            Assert.That(p.Problems, Is.EqualTo(new[] { "no next signal found" }));
        });
    }

    [Test]
    public void A_turnout_before_the_next_signal_stops_the_search() {
        var p = TrackTopology.Of(Layout(Panel("p", B(0, 1, "A"), B(1, 1, "B"), new PieceConfig("turnout-left", 2, 1) { Turnout = "t2" }, S(3, 1),
            Sig("s1", 0, 2, 90), Sig("s9", 3, 2, 90)))).Protects("s1");

        Assert.Multiple(() => {
            Assert.That((p.Next, p.NextSignal), Is.EqualTo(("B", (string?)null)));
            Assert.That(p.Problems, Is.EqualTo(new[] { "a turnout before the next signal" }));
        });
    }

    [Test]
    public void A_second_facing_turnout_before_a_block_is_said() {
        // The demo's main line: t1's through leg runs into t2's toe before any block.
        var p = TrackTopology.Of(Layout(Panel("p", B(0, 1, "A"), new PieceConfig("turnout-right", 1, 1) { Turnout = "t1" },
            new PieceConfig("turnout-left", 2, 1) { Turnout = "t2" }, B(3, 1, "D"), new PieceConfig("corner", 2, 2) { Rotation = 45 }, B(3, 2, "C"),
            Sig("s1", 0, 2, 90)))).Protects("s1");

        Assert.Multiple(() => {
            Assert.That((p.Turnout, p.Next, p.Diverging), Is.EqualTo(("t1", (string?)null, "C")));
            Assert.That(p.Problems, Does.Contain("when normal: another facing turnout before any block"));
        });
    }

    [Test]
    public void A_signal_beside_its_facing_turnout_protects_both_ways() {
        // Row 1: Z, A, t1 (toe west), B; t1's diverging leg runs north-east to C. s1 beside t1; s0 at the end of Z.
        var t = TrackTopology.Of(Layout(Panel("p", B(0, 1, "Z"), B(1, 1, "A"), new PieceConfig("turnout-left", 2, 1) { Turnout = "t1" }, B(3, 1, "B"),
            new PieceConfig("corner", 3, 0) { Rotation = 180 }, B(4, 0, "C"), Sig("s1", 2, 2, 90), Sig("s0", 0, 2, 90))));
        var p = t.Protects("s1");

        Assert.Multiple(() => {
            Assert.That((p.Turnout, p.Next, p.Diverging), Is.EqualTo(("t1", "B", "C")));
            Assert.That(t.Protects("s0").NextSignal, Is.EqualTo("s1"), "the signal before it stops at the turnout and finds it there");
        });
    }

    [Test]
    public void Track_on_both_sides_is_said() {
        // Double track on rows 0 and 2; s1 between them, facing east.
        var p = TrackTopology.Of(Layout(Panel("p", B(0, 0, "W1"), B(1, 0, "W2"), B(0, 2, "E1"), B(1, 2, "E2"), Sig("s1", 0, 1, 90)))).Protects("s1");

        Assert.Multiple(() => {
            Assert.That(p.Place!.BothSides, Is.True);
            Assert.That(p.Problems, Does.Contain("track on both sides; the one on its left is used"));
        });
    }

    [Test]
    public void Drawn_on_two_panels_the_first_by_id_is_used() {
        var p = TrackTopology.Of(Layout(Line() with { Id = "b" }, Line() with { Id = "a" })).Protects("s1");

        Assert.Multiple(() => {
            Assert.That(p.Place!.Signal.Panel, Is.EqualTo("a"));
            Assert.That(p.Next, Is.EqualTo("B"));
            Assert.That(p.Problems, Does.Contain("drawn on 2 panels; the first, 'a', is used"));
        });
    }

    [Test]
    public void Not_drawn_is_said() {
        var p = TrackTopology.Of(Layout(Line())).Protects("zz");

        Assert.Multiple(() => {
            Assert.That(p.Place, Is.Null);
            Assert.That(p.Problems, Is.EqualTo(new[] { "not drawn on any panel" }));
        });
    }

    [Test]
    public void A_signal_at_a_wye_protects_both_ways() {
        // Row 1: 0 block A, 1 wye w (toe west); north-east leg to 2 (block N), south-east leg to 3 (block S).
        var p = TrackTopology.Of(Layout(Panel("p",
            B(0, 1, "A"), new PieceConfig("wye", 1, 1) { Turnout = "w" }, S(2, 0, 135) with { Block = "N" }, S(2, 2, 45) with { Block = "S" },
            Sig("s1", 0, 2, 90)))).Protects("s1");

        Assert.That((p.Turnout, p.Next, p.Diverging), Is.EqualTo(("w", "N", "S")));
    }

    [Test]
    public void A_signal_at_a_three_way_says_it_is_not_worked_out() {
        var p = TrackTopology.Of(Layout(Panel("p",
            B(0, 1, "A"), new PieceConfig("three-way", 1, 1) { Turnout = "t1", Turnout2 = "t2" }, B(2, 1, "B"), Sig("s1", 0, 2, 90)))).Protects("s1");

        Assert.Multiple(() => {
            Assert.That(p.Problems, Is.EqualTo(new[] { "signals at 3-way turnouts and slips are not worked out yet" }));
            Assert.That(p.Next, Is.Null);
        });
    }
}
