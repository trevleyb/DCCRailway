using System.Globalization;
using System.Xml.Linq;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Import;

/// <summary>
/// The Layout Editor drawings of a JMRI panel file: each becomes a panel of grid pieces, its track laid on squares of JMRI's own
/// grid (made bigger until the panel fits in 200 squares each way) through <see cref="GridTrack"/>. Mainline track names the line
/// <c>main</c>, track paints its block, turnouts and single crossovers keep their turnout, slips keep their two, labels become
/// text, and curved track bends with curves. What this version does not draw (sensor and signal icons, shapes, turntables, other turnout types) is left out with
/// a notice, as are squares no piece fits exactly. The drawing is offered as the whole-layout drawing when the layout has none.
/// </summary>
public sealed partial class JmriPanelImporter {
    private static readonly HashSet<string> Drawn = ["tracksegment", "positionablepoint", "layoutturnout", "layoutSlip", "positionablelabel", "layoutTrackDrawingOptions"];
    private static readonly HashSet<string> OtherEditors = ["paneleditor", "ControlPanelEditor", "switchboardeditor"];

    private static void ProposeDrawings(JmriFile f) {
        var others = f.Root.Elements().Count(e => OtherEditors.Contains(e.Name.LocalName));
        if (others > 0) {
            f.Notices.Add(new ImportNotice($"{others} other panels left out: only Layout Editor drawings are imported", ConfigKind.Panels, []));
        }
        var files = new HashSet<string>(StringComparer.Ordinal);
        foreach (var le in f.Root.Elements("LayoutEditor")) {
            if (((string?)le.Attribute("name"))?.Trim() is not { Length: > 0 } id) continue;
            var file = ConfigKinds.PanelFile(id);
            if (file == ConfigKinds.PanelFile("")) f.Skipped.Add(new ImportSkipped(ConfigKind.Panels, id, null, NoFileNameReason));
            else if (!files.Add(file)) f.Skipped.Add(new ImportSkipped(ConfigKind.Panels, id, null, SameFileReason));
            else ProposeDrawing(f, le, id);
        }
    }

    private static void ProposeDrawing(JmriFile f, XElement le, string id) {
        var notices = new List<string>();
        var points = le.Elements("positionablepoint")
            .Where(p => (string?)p.Attribute("ident") is not null)
            .GroupBy(p => (string)p.Attribute("ident")!).ToDictionary(g => g.Key, g => g.First());
        var turnouts = le.Elements("layoutturnout")
            .Where(t => (string?)t.Attribute("ident") is not null)
            .GroupBy(t => (string)t.Attribute("ident")!).ToDictionary(g => g.Key, g => g.First());
        var slips = le.Elements("layoutSlip")
            .Where(t => (string?)t.Attribute("ident") is not null)
            .GroupBy(t => (string)t.Attribute("ident")!).ToDictionary(g => g.Key, g => g.First());
        var turntables = le.Elements("layoutturntable")
            .Where(t => (string?)t.Attribute("ident") is not null)
            .GroupBy(t => (string)t.Attribute("ident")!).ToDictionary(g => g.Key, g => g.First());

        // The square size: JMRI's grid, made bigger until the panel fits.
        var spots = new List<Pt>();
        foreach (var p in points.Values) if (At(p, "x", "y") is { } pt) spots.Add(pt);
        foreach (var t in turnouts.Values) {
            foreach (var p in new[] { "cen", "a", "b", "c", "d" }) if (At(t, "x" + p, "y" + p) is { } pt) spots.Add(pt);
        }
        foreach (var sl in slips.Values) spots.AddRange(SlipPoints(sl) ?? []);
        var labels = le.Elements("positionablelabel").Where(l => !string.IsNullOrWhiteSpace((string?)l.Attribute("text"))).ToList();
        foreach (var l in labels) if (At(l, "x", "y") is { } pt) spots.Add(pt);
        if (spots.Count == 0) return;
        // The square size: JMRI's grid (a sane one), made bigger until the drawing's own extent fits, counted from its top left.
        var grid = Number(le, "gridSize") is { } g0 && g0 is >= 1 and <= 1000 ? g0 : 10;
        double minX = spots.Min(s => s.X), minY = spots.Min(s => s.Y), maxX = spots.Max(s => s.X), maxY = spots.Max(s => s.Y);
        var extent = Math.Max(maxX - minX, maxY - minY);
        if (extent > MaxExtent) {
            f.Notices.Add(new ImportNotice($"panel '{id}' left out: its drawing spans {extent:0} pixels, too far to draw", ConfigKind.Panels, [id]));
            return;
        }
        var k = Math.Max(1, (int)Math.Ceiling(extent / (grid * (PanelConfig.MaxSize - 3))));
        double cell;
        int cols, rows, originCol, originRow;
        while (true) {
            cell = grid * k++;
            originCol = (int)Math.Floor(minX / cell);
            originRow = (int)Math.Floor(minY / cell);
            cols = (int)Math.Round(maxX / cell) - originCol + 2;
            rows = (int)Math.Round(maxY / cell) - originRow + 2;
            if (cols <= PanelConfig.MaxSize && rows <= PanelConfig.MaxSize) break;
        }
        Square Sq(Pt p) => new(Math.Clamp((int)Math.Round(p.X / cell) - originCol, 0, cols - 1), Math.Clamp((int)Math.Round(p.Y / cell) - originRow, 0, rows - 1));

        var dropped = new HashSet<(ConfigKind, string)>();
        string? Ref(ConfigKind kind, string? name) {
            if (string.IsNullOrWhiteSpace(name)) return null;
            var resolved = f.Resolve(kind, name);
            if (resolved is null) dropped.Add((kind, name.Trim()));
            return resolved;
        }
        TrackLook Look(string? block, bool main, bool hidden) => new(main ? ImportLines.Main : null, Ref(ConfigKind.Blocks, block), hidden);

        Pt? End(string? name, string? type) {
            if (name is null || type is null) return null;
            if (type == "POS_POINT") return points.TryGetValue(name, out var p) ? At(p, "x", "y") : null;
            if (type.StartsWith("TURNOUT_", StringComparison.Ordinal) && type.Length == 9 && turnouts.TryGetValue(name, out var t)) {
                var letter = char.ToLowerInvariant(type[8]).ToString();
                return At(t, "x" + letter, "y" + letter);
            }
            if (type.StartsWith("SLIP_", StringComparison.Ordinal) && type.Length == 6 && "ABCD".IndexOf(type[5]) is >= 0 and var end
                && slips.TryGetValue(name, out var sl) && SlipPoints(sl) is { } sp)
                return sp[end];
            if (type.StartsWith("TURNTABLE_RAY_", StringComparison.Ordinal) && turntables.TryGetValue(name, out var table)
                && int.TryParse(type["TURNTABLE_RAY_".Length..], out var index)
                && table.Elements("raytrack").FirstOrDefault(r => (int?)r.Attribute("index") == index) is { } ray
                && At(table, "xcen", "ycen") is { } centre && Number(table, "radius") is { } radius && Number(ray, "angle") is { } angle) {
                var θ = angle * Math.PI / 180; // JMRI: 0 north, clockwise
                return new Pt(centre.X + radius * Math.Sin(θ), centre.Y - radius * Math.Cos(θ));
            }
            return null;
        }

        var track = new GridTrack();
        var unjoined = 0;
        var mainTurnouts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in le.Elements("tracksegment")) {
            var main = Yes(s, "mainline");
            var a = End((string?)s.Attribute("connect1name"), (string?)s.Attribute("type1"));
            var b = End((string?)s.Attribute("connect2name"), (string?)s.Attribute("type2"));
            if (a is null || b is null) { unjoined++; continue; }
            var curved = Yes(s, "bezier") || Yes(s, "arc") || Yes(s, "circle");
            track.Run(Sq(a.Value), Sq(b.Value), Look((string?)s.Attribute("blockname"), main, Yes(s, "dashed") || Yes(s, "hidden")) with { Curved = curved });
            if (main) {
                foreach (var (n, t) in new[] { ("connect1name", "type1"), ("connect2name", "type2") }) {
                    if (((string?)s.Attribute(t)) is { } kind && (kind.StartsWith("TURNOUT_", StringComparison.Ordinal) || kind.StartsWith("SLIP_", StringComparison.Ordinal))
                        && (string?)s.Attribute(n) is { } tn) mainTurnouts.Add(tn);
                }
            }
        }

        var otherTypes = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (ident, t) in turnouts) {
            var type = (string?)t.Attribute("type") ?? "";
            Pt? centre = At(t, "xcen", "ycen"), pa = At(t, "xa", "ya"), pb = At(t, "xb", "yb"), pc = At(t, "xc", "yc"), pd = At(t, "xd", "yd");
            var main = mainTurnouts.Contains(ident);
            var hidden = Yes(t, "hidden");
            var block = (string?)t.Attribute("blockname");
            TrackLook LegLook(string attribute) => Look((string?)t.Attribute(attribute) is { Length: > 0 } b ? b : block, main, hidden);
            switch (type) {
                case "LH_TURNOUT" or "RH_TURNOUT" or "WYE_TURNOUT" when centre is { } c && pa is { } a && pb is { } b && pc is { } cc: {
                    var turnout = Ref(ConfigKind.Turnouts, (string?)t.Attribute("turnoutname"));
                    var look = Look(block, main, hidden);
                    track.Run(Sq(c), Sq(a), look);
                    track.Run(Sq(c), Sq(b), look);
                    track.Run(Sq(c), Sq(cc), look);
                    track.Turnout(Sq(c), turnout);
                    break;
                }
                case "RH_XOVER" or "LH_XOVER" when pa is { } a && pb is { } b && pc is { } c && pd is { } d: {
                    var turnout = Ref(ConfigKind.Turnouts, (string?)t.Attribute("turnoutname"));
                    Pt top = new((a.X + b.X) / 2, (a.Y + b.Y) / 2), bottom = new((d.X + c.X) / 2, (d.Y + c.Y) / 2);
                    track.Run(Sq(a), Sq(top), Look(block, main, hidden));
                    track.Run(Sq(top), Sq(b), LegLook("blockbname"));
                    track.Run(Sq(d), Sq(bottom), LegLook("blockdname"));
                    track.Run(Sq(bottom), Sq(c), LegLook("blockcname"));
                    track.Run(Sq(top), Sq(bottom), Look(block, main, hidden));
                    track.Turnout(Sq(top), turnout);
                    track.Turnout(Sq(bottom), turnout);
                    break;
                }
                default:
                    otherTypes[type.Length > 0 ? type : "untyped"] = otherTypes.GetValueOrDefault(type.Length > 0 ? type : "untyped") + 1;
                    break;
            }
        }
        foreach (var (ident, sl) in slips) {
            if (SlipPoints(sl) is not [var a, var b, var c, var d]) continue;
            var centre = At(sl, "xcen", "ycen")!.Value;
            var look = Look((string?)sl.Attribute("blockname"), mainTurnouts.Contains(ident), Yes(sl, "hidden"));
            foreach (var end in new[] { a, b, c, d }) track.Run(Sq(centre), Sq(end), look);
            track.Slip(Sq(centre), Ref(ConfigKind.Turnouts, (string?)sl.Element("turnout")), Ref(ConfigKind.Turnouts, (string?)sl.Element("turnoutB")),
                (string?)sl.Attribute("slipType") == "DOUBLE_SLIP");
        }
        foreach (var p in points.Values) {
            if ((string?)p.Attribute("type") == "END_BUMPER" && At(p, "x", "y") is { } pt) track.End(Sq(pt));
        }

        var laid = track.Pieces();
        var pieces = new List<PieceConfig>(laid.Pieces);
        var outside = 0;
        foreach (var l in labels) {
            if (At(l, "x", "y") is not { } pt) continue;
            var col = (int)Math.Round(pt.X / cell) - originCol;
            var row = (int)Math.Round(pt.Y / cell) - originRow;
            if (col < 0 || row < 0 || col >= cols || row >= rows) { outside++; continue; }
            var text = ((string)l.Attribute("text")!).Trim();
            var size = (int?)Number(l, "size") is > 0 and var sized ? (int?)sized : null; // a size of 0 or less is no size
            var width = Math.Min(Math.Max(1, (int)Math.Ceiling(text.Length * (size ?? 12) * 0.6 / cell)), cols - col);
            var degrees = (int?)Number(l, "degrees") is { } d ? (d % 360 + 360) % 360 : 0;
            pieces.Add(new PieceConfig(PieceTypes.Text, col, row) {
                Text = text, Size = size, Width = width == 1 ? null : width, Rotation = degrees != 0 && degrees % 45 == 0 ? degrees : null
            });
        }

        foreach (var group in le.Elements().Where(e => !Drawn.Contains(e.Name.LocalName)).GroupBy(e => e.Name.LocalName).OrderBy(g => g.Key, StringComparer.Ordinal)) {
            notices.Add($"{group.Count()} {group.Key} items on panel '{id}' left out: this version does not draw them");
        }
        foreach (var (type, n) in otherTypes) {
            notices.Add($"{n} {type} turnouts on panel '{id}' left out: this version draws left, right and wye turnouts and single crossovers");
        }
        if (unjoined > 0) notices.Add($"{unjoined} track pieces on panel '{id}' left out: they join something this version does not draw");
        if (laid.Crowded > 0) notices.Add($"{laid.Crowded} turnouts on panel '{id}' share a square with another and are not on the panel: draw them in the editor");
        if (laid.Approximate > 0) notices.Add($"{laid.Approximate} squares on panel '{id}' drawn approximately: check them in the editor");
        if (dropped.Count > 0) notices.Add($"{dropped.Count} turnouts, blocks or buttons on panel '{id}' are not imported: the references to them were dropped");
        if (outside > 0) notices.Add($"{outside} labels on panel '{id}' outside its grid left out");

        if (pieces.Any(p => p.Line == ImportLines.Main)) ImportLines.Offer(f.Planner, ImportLines.Main);
        var panel = new PanelConfig(id, cols, rows, pieces);
        // The importer sets the grid and pieces: a name or note the user gave the panel is kept.
        f.Planner.Offer(ConfigKind.Panels, panel, (old, p) => p with { Name = old.Name, Note = old.Note }, id, null, null, null);
        foreach (var text in notices) f.Notices.Add(new ImportNotice(text, ConfigKind.Panels, [id]));
        if (f.Config.Display?.WholeLayout is null) f.Notices.Add(new ImportNotice($"panel '{id}' {WholeLayoutNotice}", ConfigKind.Panels, [id]));
    }

    /// <summary>The widest drawing read, in JMRI's pixels; one wider is a file this version cannot sensibly draw.</summary>
    private const double MaxExtent = 1_000_000;

    private readonly record struct Pt(double X, double Y);

    /// <summary>A slip's four ends A, B, C, D: JMRI stores A and B; C and D are their opposites through the centre.</summary>
    private static Pt[]? SlipPoints(XElement slip) =>
        At(slip, "xcen", "ycen") is { } c && At(slip, "xa", "ya") is { } a && At(slip, "xb", "yb") is { } b
            ? [a, b, new Pt(2 * c.X - a.X, 2 * c.Y - a.Y), new Pt(2 * c.X - b.X, 2 * c.Y - b.Y)]
            : null;

    private static Pt? At(XElement e, string x, string y) => Number(e, x) is { } px && Number(e, y) is { } py ? new Pt(px, py) : null;

    private static double? Number(XElement e, string attribute) =>
        double.TryParse((string?)e.Attribute(attribute), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;

    private static bool Yes(XElement e, string attribute) => string.Equals((string?)e.Attribute(attribute), "yes", StringComparison.OrdinalIgnoreCase);
}
