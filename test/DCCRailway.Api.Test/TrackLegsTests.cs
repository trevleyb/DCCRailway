using System.Text.Json;
using DCCRailway.Common.Types;
using DCCRailway.Service.Config;
using DCCRailway.Service.Topology;
using static DCCRailway.Service.Topology.TrackLegs;

namespace DCCRailway.Api.Test;

/// <summary>Track legs and ways in the shared library, so the server and the browser read a panel's track the same way.</summary>
public class TrackLegsTests {
    private static (int, LegKind)[] LegsOf(PieceConfig piece) => [.. Legs(piece).Select(l => (l.Direction, l.Kind)).OrderBy(l => l.Direction)];

    /// <summary>A way written as the table writes it: "6-2 FC SC".</summary>
    private static string Write(TrackWay way) {
        var needs = string.Join(" ", way.Needs.Select(n => (n.Slot == TurnoutSlot.First ? "F" : "S") + (n.State == DCCTurnoutState.Closed ? "C" : "T")));
        var b = way.B == Away ? "A" : way.B.ToString();
        return needs.Length == 0 ? $"{way.A}-{b}" : $"{way.A}-{b} {needs}";
    }

    private static string[] WaysOf(PieceConfig piece) => [.. Ways(piece).Select(Write)];

    private static PieceConfig P(string type) => new(type, 0, 0);

    private const LegKind S = LegKind.Straight, E = LegKind.End, X = LegKind.Through, D = LegKind.Diverging;

    [Test]
    public void Every_type_has_the_legs_and_ways_in_the_table() {
        Assert.Multiple(() => {
            foreach (var t in new[] { "straight", "bridge", "tunnel-mouth" }) {
                Assert.That(LegsOf(P(t)), Is.EqualTo(new[] { (2, S), (6, S) }), t);
                Assert.That(WaysOf(P(t)), Is.EqualTo(new[] { "6-2" }), t);
            }
            Assert.That(LegsOf(P("diagonal")), Is.EqualTo(new[] { (1, S), (5, S) }));
            Assert.That(WaysOf(P("diagonal")), Is.EqualTo(new[] { "5-1" }));
            foreach (var t in new[] { "corner", "curve" }) {
                Assert.That(LegsOf(P(t)), Is.EqualTo(new[] { (1, S), (6, S) }), t);
                Assert.That(WaysOf(P(t)), Is.EqualTo(new[] { "6-1" }), t);
            }
            Assert.That(LegsOf(P("crossing")), Is.EqualTo(new[] { (1, S), (2, S), (5, S), (6, S) }));
            Assert.That(WaysOf(P("crossing")), Is.EqualTo(new[] { "6-2", "5-1" }));
            foreach (var t in new[] { "end-t", "end-dot" }) {
                Assert.That(LegsOf(P(t)), Is.EqualTo(new[] { (6, E) }), t);
                Assert.That(WaysOf(P(t)), Is.Empty, t);
            }
            Assert.That(LegsOf(P("link")), Is.EqualTo(new[] { (6, S) }));
            Assert.That(WaysOf(P("link")), Is.EqualTo(new[] { "6-A" }));
            Assert.That(LegsOf(P("turnout-left")), Is.EqualTo(new[] { (1, D), (2, X), (6, S) }));
            Assert.That(WaysOf(P("turnout-left")), Is.EqualTo(new[] { "6-2 FC", "6-1 FT" }));
            Assert.That(LegsOf(P("turnout-right")), Is.EqualTo(new[] { (2, X), (3, D), (6, S) }));
            Assert.That(WaysOf(P("turnout-right")), Is.EqualTo(new[] { "6-2 FC", "6-3 FT" }));
            Assert.That(LegsOf(P("wye")), Is.EqualTo(new[] { (1, X), (3, D), (6, S) }));
            Assert.That(WaysOf(P("wye")), Is.EqualTo(new[] { "6-1 FC", "6-3 FT" }));
            Assert.That(LegsOf(P("three-way")), Is.EqualTo(new[] { (1, D), (2, X), (3, D), (6, S) }));
            Assert.That(WaysOf(P("three-way")), Is.EqualTo(new[] { "6-2 FC SC", "6-1 FT SC", "6-3 FC ST" }));
            Assert.That(LegsOf(P("slip")), Is.EqualTo(new[] { (1, S), (2, S), (5, S), (6, S) }));
            Assert.That(WaysOf(P("slip")), Is.EqualTo(new[] { "6-2 FC SC", "5-1 FC SC", "6-1 FT ST" }));
            Assert.That(WaysOf(P("slip") with { Double = true }), Is.EqualTo(new[] { "6-2 FC SC", "5-1 FC SC", "6-1 FT ST", "5-2 FT ST" }));
            Assert.That(LegsOf(P("turnout-right") with { Rotation = 45 }), Is.EqualTo(new[] { (3, X), (4, D), (7, S) }), "turned 45°, as every piece is");
            Assert.That(LegsOf(P("text")), Is.Empty);
            Assert.That(WaysOf(P("text")), Is.Empty);
        });
    }

    [Test]
    public void A_flipped_left_turnout_is_a_right_turnout() {
        Assert.Multiple(() => {
            foreach (var r in new[] { 0, 45, 90, 135, 180, 225, 270, 315 }) {
                Assert.That(WaysOf(P("turnout-left") with { Flip = true, Rotation = r }), Is.EqualTo(WaysOf(P("turnout-right") with { Rotation = r })), $"{r}°");
                Assert.That(LegsOf(P("turnout-right") with { Flip = true, Rotation = r }), Is.EqualTo(LegsOf(P("turnout-left") with { Rotation = r })), $"{r}° the other way");
            }
        });
        Assert.That(LegsOf(P("turnout-left") with { Flip = true }), Is.EqualTo(new[] { (2, X), (3, D), (6, S) }));
    }

    [Test]
    public void Every_type_turned_and_flipped_keeps_ways_on_its_legs() {
        Assert.Multiple(() => {
            foreach (var type in PieceTypes.Track)
            foreach (var rotation in Enumerable.Range(0, 8).Select(i => i * 45))
            foreach (var flip in new[] { false, true }) {
                var piece = P(type) with { Rotation = rotation, Flip = flip, Double = type == "slip" ? true : null };
                var legs = Legs(piece).Select(l => l.Direction).ToHashSet();
                var name = $"{type} {rotation} flip {flip}";
                Assert.That(legs.All(d => d is >= 0 and <= 7), name);
                foreach (var way in Ways(piece)) {
                    Assert.That(legs.Contains(way.A), $"{name}: {Write(way)}");
                    Assert.That(way.B == Away || legs.Contains(way.B), $"{name}: {Write(way)}");
                }
            }
        });
    }

    private static Func<string, DCCTurnoutState?> States(params (string, DCCTurnoutState)[] states) =>
        id => states.Where(s => s.Item1 == id).Select(s => (DCCTurnoutState?)s.Item2).FirstOrDefault();

    [Test]
    public void A_three_way_with_both_thrown_sets_no_way() {
        var piece = P("three-way") with { Turnout = "t1", Turnout2 = "t2" };
        Assert.That(SetWays(piece, States(("t1", DCCTurnoutState.Thrown), ("t2", DCCTurnoutState.Thrown))), Is.Not.Null.And.Empty);
        Assert.That(SetWays(piece, States(("t1", DCCTurnoutState.Closed), ("t2", DCCTurnoutState.Thrown)))!.Select(Write), Is.EqualTo(new[] { "6-3 FC ST" }));
    }

    [Test]
    public void A_slip_naming_one_turnout_is_not_known() {
        var piece = P("slip") with { Turnout = "t1" };
        Assert.That(SetWays(piece, States(("t1", DCCTurnoutState.Closed))), Is.Null);
        Assert.That(SetWays(P("turnout-left") with { Turnout = "t1" }, States(("t1", DCCTurnoutState.Unknown))), Is.Null, "not known");
        Assert.That(SetWays(P("turnout-left") with { Turnout = "t1" }, States()), Is.Null, "no state at all");
        Assert.That(SetWays(P("straight"), States())!.Select(Write), Is.EqualTo(new[] { "6-2" }), "plain track needs nothing");
        Assert.That(TurnoutIds(piece), Is.EqualTo(new string?[] { "t1", null }));
        Assert.That(TurnoutIds(P("turnout-left") with { Turnout = "t1" }), Is.EqualTo(new string?[] { "t1" }));
        Assert.That(TurnoutIds(P("straight")), Is.Empty);
    }

    [Test]
    public void End_pieces_are_buffers_and_links_are_not() {
        Assert.Multiple(() => {
            Assert.That(IsBuffer(P("end-t"), 6), Is.True);
            Assert.That(IsBuffer(P("end-dot") with { Rotation = 180 }, 2), Is.True);
            Assert.That(IsBuffer(P("end-dot"), 2), Is.False);
            Assert.That(IsBuffer(P("link"), 6), Is.False);
            Assert.That(IsBuffer(P("straight"), 6), Is.False);
        });
    }

    [Test]
    public void Kinds_and_rotation() {
        Assert.Multiple(() => {
            Assert.That(IsTrack(P("curve")), Is.True);
            Assert.That(IsTrack(P("link")), Is.True);
            Assert.That(IsTrack(P("button")), Is.False);
            Assert.That(IsTurnout(P("slip")), Is.True);
            Assert.That(IsTurnout(P("crossing")), Is.False);
            Assert.That(Steps(P("straight") with { Rotation = 315 }), Is.EqualTo(7));
            Assert.That(PieceTypes.All, Has.Count.EqualTo(26));
            Assert.That(PieceTypes.Turnouts, Is.EqualTo(new[] { "turnout-left", "turnout-right", "wye", "three-way", "slip" }));
            Assert.That(PieceTypes.TwoTurnouts, Is.EqualTo(new[] { "three-way", "slip" }));
            Assert.That(PieceTypes.Resizable, Is.EqualTo(new[] { "turntable", "platform", "building", "water", "text" }));
            Assert.That(typeof(TrackLegs).Assembly, Is.SameAs(typeof(PieceConfig).Assembly), "in the shared library");
        });
    }
}

public class PieceConfigTests {
    [Test]
    public void An_old_field_is_refused() {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PieceConfig>("""{"type":"straight","col":0,"row":0,"style":"arrow"}""",
            new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }
}
