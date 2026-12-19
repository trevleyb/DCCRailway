using DCCRailway.Service.Config;
using DCCRailway.Web.Panels;

namespace DCCRailway.Web.Test.Panels;

/// <summary>Legs to a track piece and back: the editor draws with what the view draws.</summary>
[TestFixture]
public class TrackShapesTests {
    private static IReadOnlySet<int> Legs(params int[] legs) => legs.ToHashSet();

    [Test]
    public void Every_track_piece_at_every_rotation_round_trips() {
        foreach (var type in PieceTypes.Track) {
            for (var rotation = 0; rotation < 360; rotation += 45) {
                var piece = new PieceConfig(type, 2, 3) { Rotation = rotation };
                var legs = TrackShapes.LegsOf(piece);
                var made = TrackShapes.PieceFor(legs, 2, 3);
                Assert.That(made, Is.Not.Null, $"{type} at {rotation}");
                Assert.Multiple(() => {
                    Assert.That(TrackShapes.LegsOf(made!), Is.EquivalentTo(legs), $"{type} at {rotation}");
                    Assert.That((made!.Col, made.Row), Is.EqualTo((2, 3)));
                });
            }
        }
    }

    [Test]
    public void Opposite_legs_are_a_straight() {
        Assert.That(TrackShapes.PieceFor(Legs(2, 6), 0, 0) is { Type: "straight", Rotation: 0 or null });
        Assert.That(TrackShapes.PieceFor(Legs(3, 7), 0, 0) is { Type: "straight", Rotation: 45 });
        Assert.That(TrackShapes.PieceFor(Legs(0, 4), 0, 0) is { Type: "straight", Rotation: 90 });
    }

    [Test]
    public void Legs_three_apart_are_a_corner() {
        Assert.That(TrackShapes.PieceFor(Legs(1, 6), 0, 0) is { Type: "corner", Rotation: 0 or null });
        Assert.That(TrackShapes.PieceFor(Legs(2, 5), 0, 0) is { Type: "corner", Rotation: 180 });
    }

    [Test]
    public void A_straight_with_a_leg_beside_its_far_end_is_a_turnout() {
        Assert.That(TrackShapes.PieceFor(Legs(6, 2, 1), 0, 0) is { Type: "turnout-left", Rotation: 0 or null });
        Assert.That(TrackShapes.PieceFor(Legs(6, 2, 3), 0, 0) is { Type: "turnout-right", Rotation: 0 or null });
        Assert.That(TrackShapes.PieceFor(Legs(5, 1, 2), 0, 0) is { Type: "turnout-right", Rotation: 45 });
    }

    [Test]
    public void Legs_no_piece_has_are_null() {
        Assert.That(TrackShapes.PieceFor(Legs(2, 4), 0, 0), Is.Null, "a right angle");
        Assert.That(TrackShapes.PieceFor(Legs(2), 0, 0), Is.Null);
        Assert.That(TrackShapes.PieceFor(Legs(0, 2, 4, 6), 0, 0), Is.Null, "a crossing");
        Assert.That(TrackShapes.PieceFor(Legs(6, 2, 4), 0, 0), Is.Null, "a branch at a right angle");
    }

    [Test]
    public void Keep_carries_line_block_turnout_and_hidden() {
        var old = new PieceConfig("straight", 1, 1) { Line = "main", Block = "A", Hidden = true, Turnout = "t1", Color = "#000000", Layer = 2, Style = "platform" };

        var made = TrackShapes.PieceFor(Legs(6, 2, 1), 1, 1, old)!;

        Assert.That(made, Is.EqualTo(new PieceConfig("turnout-left", 1, 1) {
            Rotation = made.Rotation, Line = "main", Block = "A", Hidden = true, Turnout = "t1", Color = "#000000", Layer = 2
        }), "a style belongs to a straight and is not kept on a turnout");
    }
}
