using DCCRailway.Service.Topology;
using DCCRailway.Service.Config;

namespace DCCRailway.Web.Panels;

/// <summary>
/// Legs to a track piece and back, so the editor draws with the shapes the view draws: two opposite legs are a straight, two
/// legs three steps apart a corner, and a straight with a third leg beside its far end a turnout (left when the extra leg is
/// anticlockwise of the through leg, right when clockwise). Directions are 0 north, clockwise to 7 north-west.
/// </summary>
public static class TrackShapes {
    /// <summary>The directions of the piece's legs.</summary>
    public static IReadOnlySet<int> LegsOf(PieceConfig piece) => PanelGeometry.Legs(piece).Select(l => l.Direction).ToHashSet();

    /// <summary>
    /// The track piece at (<paramref name="col"/>, <paramref name="row"/>) whose legs are exactly <paramref name="legs"/>; null
    /// when no piece has them. <paramref name="keep"/>'s line, block, hidden, turnout, colour, layer and opacity are carried over, and its style when both are straights.
    /// </summary>
    public static PieceConfig? PieceFor(IReadOnlySet<int> legs, int col, int row, PieceConfig? keep = null) {
        var (type, steps) = Shape(legs.Select(Wrap).ToHashSet());
        if (type is null) return null;
        var piece = new PieceConfig(type, col, row) {
            Rotation = steps == 0 ? null : steps * 45,
            Line = keep?.Line, Block = keep?.Block, Hidden = keep?.Hidden, Turnout = keep?.Turnout, Color = keep?.Color, Layer = keep?.Layer,
            Opacity = keep?.Opacity, Style = type == PieceTypes.Straight && keep?.Type == PieceTypes.Straight ? keep.Style : null
        };
        // The patterns are checked, not trusted: what is made must have exactly the legs asked for.
        return LegsOf(piece).SetEquals(legs.Select(Wrap)) ? piece : null;
    }

    private static (string? Type, int Steps) Shape(HashSet<int> legs) {
        var l = legs.Order().ToArray();
        switch (l.Length) {
            case 2 when Wrap(l[1] - l[0]) == 4:
                return (PieceTypes.Straight, Wrap(l[0] - 2) % 4);
            case 2 when Wrap(l[1] - l[0]) is 3 or 5:
                // A corner's legs at rotation r are 1+r and 6+r.
                foreach (var a in l) {
                    var r = Wrap(a - 1);
                    if (legs.SetEquals([Wrap(1 + r), Wrap(6 + r)])) return (PieceTypes.Corner, r);
                }
                return (null, 0);
            case 3:
                foreach (var s in l) {
                    var x = Wrap(s + 4);
                    if (!legs.Contains(x)) continue;
                    var d = legs.Single(v => v != s && v != x);
                    if (d == Wrap(x - 1)) return (PieceTypes.TurnoutLeft, Wrap(x - 2));
                    if (d == Wrap(x + 1)) return (PieceTypes.TurnoutRight, x % 2 == 0 ? Wrap(x - 2) : x);
                }
                return (null, 0);
            default:
                return (null, 0);
        }
    }

    private static int Wrap(int direction) => ((direction % 8) + 8) % 8;
}
