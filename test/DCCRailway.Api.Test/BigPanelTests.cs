using System.Diagnostics;
using DCCRailway.Service.Config;
using DCCRailway.Service.Topology;
using static DCCRailway.Api.Test.TopologyTests;

namespace DCCRailway.Api.Test;

/// <summary>A real-sized panel: double track with crossovers both ways, whose paths number over a million.</summary>
public class BigPanelTests {
    /// <summary>
    /// Rows 1 and 2 run west to east over <c>cols</c> columns. Every third column from 1 has a crossover: alternately down (a right
    /// turnout on row 1 diverging south-east into a right turnout turned 180° on row 2) and up (a left turnout on row 2 diverging
    /// north-east into a left turnout turned 180° on row 1). The rest is straight track. Returns the panel and the pieces at the
    /// west and east ends of row 1.
    /// </summary>
    internal static (PanelConfig Panel, int West, int East) DoubleTrack(int crossovers) {
        var cols = 3 * crossovers + 2;
        var pieces = new List<PieceConfig>();
        var taken = new HashSet<(int, int)>();
        for (var k = 0; k < crossovers; k++) {
            var c = 1 + 3 * k;
            if (k % 2 == 0) {
                pieces.Add(new PieceConfig("turnout-right", c, 1) { Turnout = $"d{k}a" });
                pieces.Add(new PieceConfig("turnout-right", c + 1, 2) { Turnout = $"d{k}b", Rotation = 180 });
                taken.Add((c, 1)); taken.Add((c + 1, 2));
            } else {
                pieces.Add(new PieceConfig("turnout-left", c, 2) { Turnout = $"u{k}a" });
                pieces.Add(new PieceConfig("turnout-left", c + 1, 1) { Turnout = $"u{k}b", Rotation = 180 });
                taken.Add((c, 2)); taken.Add((c + 1, 1));
            }
        }
        int west = -1, east = -1;
        for (var row = 1; row <= 2; row++)
            for (var col = 0; col < cols; col++) {
                if (taken.Contains((col, row))) continue;
                if (row == 1 && col == 0) west = pieces.Count;
                if (row == 1 && col == cols - 1) east = pieces.Count;
                pieces.Add(S(col, row));
            }
        return (new PanelConfig("main", cols, 4, pieces), west, east);
    }

    [Test]
    public void A_trace_across_a_big_panel_finds_the_way_quickly() {
        var (panel, west, east) = DoubleTrack(20);
        var t = TrackTopology.Of(Layout(panel));
        Assert.That(t.Problems, Is.Empty, "the panel joins up");

        var clock = Stopwatch.StartNew();
        var paths = t.Trace(new TrackPlace("main", west), new TrackPlace("main", east));
        clock.Stop();

        Assert.Multiple(() => {
            Assert.That(paths, Has.Count.EqualTo(4), "there are far more than four ways");
            Assert.That(paths.All(p => p.Problems.Count == 0), Is.True);
            Assert.That(clock.Elapsed, Is.LessThan(TimeSpan.FromSeconds(1)));
        });
    }

    [Test]
    public void Suggesting_on_a_big_panel_is_quick() {
        var (panel, _, _) = DoubleTrack(20);
        var t = TrackTopology.Of(Layout(panel));

        var clock = Stopwatch.StartNew();
        var suggestions = t.Suggest([]);
        clock.Stop();

        Assert.Multiple(() => {
            Assert.That(suggestions, Is.Not.Empty, "the four ends of the double track lead to each other through crossovers");
            Assert.That(clock.Elapsed, Is.LessThan(TimeSpan.FromSeconds(1)));
        });
    }
}
