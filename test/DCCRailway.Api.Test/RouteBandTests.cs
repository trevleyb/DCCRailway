using DCCRailway.Service.Config;
using DCCRailway.Service.Topology;
using static DCCRailway.Api.Test.TopologyTests;

namespace DCCRailway.Api.Test;

/// <summary>The soft band a set route draws: its turnouts set its way and the blocks either side, to the next block or turnout.</summary>
public class RouteBandTests {
    /// <summary>The demo's main line, built here so the test does not hang on the sample.</summary>
    internal static PanelConfig MainLine() {
        static PieceConfig P(string type, int col, int row, string? block = null, int rotation = 0) =>
            new(type, col, row) { Block = block, Rotation = rotation == 0 ? null : rotation };
        return Panel("main-line",
            // row 0: B, through a tunnel to the end
            P("corner", 7, 0, "B", 180), P("tunnel-mouth", 8, 0, "B"), P("straight", 9, 0, "B") with { Hidden = true },
            P("tunnel-mouth", 10, 0, "B", 180), P("end-t", 11, 0, "B"),
            // row 1: A, t1, a plain piece, t2, D
            P("end-t", 0, 1, "A", 180), P("straight", 1, 1, "A"), P("straight", 2, 1, "A"), P("straight", 3, 1, "A"),
            P("turnout-right", 4, 1) with { Turnout = "t1" }, P("straight", 5, 1), P("turnout-left", 6, 1) with { Turnout = "t2" },
            P("straight", 7, 1, "D"), P("straight", 8, 1, "D"), P("straight", 9, 1, "D"), P("straight", 10, 1, "D"), P("end-dot", 11, 1, "D"),
            // row 2: C over a bridge, then the link to the yard
            P("curve", 5, 2, "C", 45), P("bridge", 6, 2, "C"), P("bridge", 7, 2, "C"), P("straight", 8, 2, "C"), P("straight", 9, 2, "C"),
            P("link", 10, 2) with { Panel = "yard" });
    }

    private static Dictionary<string, int> Index(PanelConfig p) =>
        Enumerable.Range(0, p.Pieces.Count).ToDictionary(i => $"{p.Pieces[i].Col},{p.Pieces[i].Row}", i => i);

    private static RouteConfig Route(params (string Id, string Position)[] turnouts) => new("r", [.. turnouts.Select(t => new RouteTurnout(t.Id, t.Position))]);

    [Test]
    public void A_route_bands_its_turnouts_and_the_blocks_either_side() {
        var panel = MainLine();
        var at = Index(panel);
        var band = TrackTopology.Of(Layout(panel)).RouteBand(Route(("t1", "thrown")));
        var pieces = band.Keys.Select(k => k.Piece).ToHashSet();
        bool Has(string cell) => pieces.Contains(at[cell]);

        Assert.Multiple(() => {
            foreach (var a in new[] { "0,1", "1,1", "2,1", "3,1" }) Assert.That(Has(a), $"A at {a}");
            foreach (var c in new[] { "5,2", "6,2", "7,2", "8,2", "9,2" }) Assert.That(Has(c), $"C at {c}");
            Assert.That(band[new TrackPlace("main-line", at["4,1"])], Is.EquivalentTo(new[] { 6, 3 }), "t1's toe and diverging legs");
            Assert.That(band[new TrackPlace("main-line", at["0,1"])], Is.EquivalentTo(new[] { 2 }), "the end piece's one leg");
            foreach (var other in new[] { "5,1", "6,1", "7,1", "11,1", "7,0", "9,0", "10,2" }) Assert.That(Has(other), Is.False, $"not {other}");
        });
    }

    [Test]
    public void The_band_stops_at_a_turnout_not_in_the_route() {
        var panel = MainLine() with { Pieces = [.. MainLine().Pieces.Select(p => p.Block is "D" ? p with { Block = null } : p)] };
        var at = Index(panel);
        // t1 normal: the band runs east over the plain piece to t2, which the route does not set, and stops there.
        var band = TrackTopology.Of(Layout(panel)).RouteBand(Route(("t1", "normal")));
        var pieces = band.Keys.Select(k => k.Piece).ToHashSet();

        Assert.Multiple(() => {
            Assert.That(pieces, Does.Contain(at["5,1"]));
            Assert.That(pieces, Does.Not.Contain(at["6,1"]));
            Assert.That(pieces, Does.Not.Contain(at["5,2"]), "the diverging side is not set");
        });
    }

    [Test]
    public void A_route_not_drawn_has_no_band() =>
        Assert.That(TrackTopology.Of(Layout(MainLine())).RouteBand(Route(("t9", "thrown"))), Is.Empty);
}
