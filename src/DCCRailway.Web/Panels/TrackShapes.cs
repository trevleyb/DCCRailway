using DCCRailway.Service.Topology;
using DCCRailway.Service.Config;

namespace DCCRailway.Web.Panels;

/// <summary>
/// Legs to a track piece and back, so the editor draws with the shapes the view draws: one leg is an end, two opposite legs a
/// straight (a diagonal when they are corners), two legs three steps apart a corner, a straight with a third leg beside its far
/// end a turnout (left when the extra leg is anticlockwise of the through leg, right when clockwise), a toe with the two legs
/// beside its opposite a wye, and with its opposite too a 3-way; two straights side by side are a crossing. A piece being
/// replaced keeps its type when that type has the same legs (a bridge, a curve, a slip). Directions are 0 north, clockwise to 7
/// north-west.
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
            Opacity = keep?.Opacity
        };
        var wanted = legs.Select(Wrap).ToHashSet();
        // The patterns are checked, not trusted: what is made must have exactly the legs asked for.
        if (!LegsOf(piece).SetEquals(wanted)) return null;
        if (keep is not null && keep.Type != type && PieceTypes.Track.Contains(keep.Type)) {
            var same = piece with { Type = keep.Type, Turnout2 = keep.Turnout2, Double = keep.Double, Panel = keep.Panel };
            if (LegsOf(same).SetEquals(wanted)) return same;
        }
        return piece;
    }

    private static (string? Type, int Steps) Shape(HashSet<int> legs) {
        var l = legs.Order().ToArray();
        switch (l.Length) {
            case 1:
                return (PieceTypes.EndT, Wrap(l[0] - 6)); // an end's leg at rotation r is 6+r
            case 2 when Wrap(l[1] - l[0]) == 4:
                // Square to the grid a straight (legs 2 and 6 at 0), corner to corner a diagonal (legs 1 and 5 at 0); each at 0 or 90.
                return l[0] % 2 == 0 ? (PieceTypes.Straight, Wrap(l[0] - 2) % 4) : (PieceTypes.Diagonal, Wrap(l[0] - 1) % 4);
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
                    // A wye's toe is at 6+r and its legs at 1+r and 3+r, either side of the toe's opposite.
                    if (!legs.Contains(x) && legs.Contains(Wrap(x - 1)) && legs.Contains(Wrap(x + 1))) return (PieceTypes.Wye, Wrap(s - 6));
                    if (!legs.Contains(x)) continue;
                    var d = legs.Single(v => v != s && v != x);
                    if (d == Wrap(x - 1)) return (PieceTypes.TurnoutLeft, Wrap(x - 2));
                    if (d == Wrap(x + 1)) return (PieceTypes.TurnoutRight, x % 2 == 0 ? Wrap(x - 2) : x);
                }
                return (null, 0);
            case 4:
                foreach (var s in l) {
                    var x = Wrap(s + 4);
                    // A 3-way's toe at 6+r, its legs at 1+r, 2+r and 3+r.
                    if (legs.SetEquals([s, x, Wrap(x - 1), Wrap(x + 1)])) return (PieceTypes.ThreeWay, Wrap(s - 6));
                    // A crossing's legs at rotation r are 1+r, 2+r, 5+r and 6+r: two straights a step apart.
                    if (legs.SetEquals([s, Wrap(s + 1), x, Wrap(x + 1)])) return (PieceTypes.Crossing, Wrap(s - 1) % 4);
                }
                return (null, 0);
            default:
                return (null, 0);
        }
    }

    private static int Wrap(int direction) => ((direction % 8) + 8) % 8;
}
