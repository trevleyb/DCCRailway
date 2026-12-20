using DCCRailway.Service.Config;
using DCCRailway.Service.Topology;

namespace DCCRailway.Api.Test;

/// <summary>Track legs in the shared library, so the server and the browser read a panel's track the same way.</summary>
public class TrackLegsTests {
    private static (int, LegKind)[] Legs(PieceConfig piece) => [.. TrackLegs.Legs(piece).Select(l => (l.Direction, l.Kind)).OrderBy(l => l.Direction)];

    [Test]
    public void The_shapes_keep_their_legs() {
        Assert.Multiple(() => {
            Assert.That(Legs(new PieceConfig("straight", 0, 0)), Is.EqualTo(new[] { (2, LegKind.Straight), (6, LegKind.Straight) }));
            Assert.That(Legs(new PieceConfig("straight", 0, 0) { Style = "terminator" }), Is.EqualTo(new[] { (2, LegKind.End), (6, LegKind.Straight) }));
            Assert.That(Legs(new PieceConfig("corner", 0, 0) { Rotation = 45 }), Is.EqualTo(new[] { (2, LegKind.Straight), (7, LegKind.Straight) }));
            Assert.That(Legs(new PieceConfig("turnout-left", 0, 0)), Is.EqualTo(new[] { (1, LegKind.Diverging), (2, LegKind.Through), (6, LegKind.Straight) }));
            Assert.That(Legs(new PieceConfig("turnout-right", 0, 0)), Is.EqualTo(new[] { (2, LegKind.Through), (3, LegKind.Diverging), (6, LegKind.Straight) }));
            Assert.That(Legs(new PieceConfig("turnout-right", 0, 0) { Rotation = 45 }),
                Is.EqualTo(new[] { (1, LegKind.Through), (2, LegKind.Diverging), (5, LegKind.Straight) }));
            Assert.That(Legs(new PieceConfig("label", 0, 0)), Is.Empty);
        });
    }

    [Test]
    public void Kinds_and_rotation() {
        Assert.Multiple(() => {
            Assert.That(TrackLegs.IsTrack(new PieceConfig("corner", 0, 0)), Is.True);
            Assert.That(TrackLegs.IsTrack(new PieceConfig("link", 0, 0)), Is.False);
            Assert.That(TrackLegs.IsTurnout(new PieceConfig("turnout-left", 0, 0)), Is.True);
            Assert.That(TrackLegs.IsTurnout(new PieceConfig("straight", 0, 0)), Is.False);
            Assert.That(TrackLegs.Steps(new PieceConfig("straight", 0, 0) { Rotation = 315 }), Is.EqualTo(7));
            Assert.That(typeof(TrackLegs).Assembly, Is.SameAs(typeof(PieceConfig).Assembly), "in the shared library");
        });
    }
}
