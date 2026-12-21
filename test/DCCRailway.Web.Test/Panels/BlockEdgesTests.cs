using DCCRailway.Service.Config;
using DCCRailway.Service.Topology;
using DCCRailway.Web.Panels;

namespace DCCRailway.Web.Test.Panels;

/// <summary>Where detector ticks go: joints between two blocks, at least one with a sensor.</summary>
public class BlockEdgesTests {
    private static PieceConfig S(int col, string? block) => new("straight", col, 0) { Block = block };

    private static IReadOnlyDictionary<int, IReadOnlySet<int>> Edges(IReadOnlyList<BlockConfig> blocks, params PieceConfig[] pieces) =>
        BlockEdges.Of(TrackTopology.Of([new PanelConfig("p", 4, 1, pieces)]), blocks, "p");

    [Test]
    public void A_tick_marks_where_two_detected_blocks_meet() {
        var edges = Edges([new BlockConfig("A", ["s1"]), new BlockConfig("B", ["s2"])], S(0, "A"), S(1, "B"));
        Assert.Multiple(() => {
            Assert.That(edges.Keys, Is.EqualTo(new[] { 0 }));
            Assert.That(edges[0], Is.EqualTo(new[] { 2 }));
        });
    }

    [Test]
    public void One_detected_block_is_enough() =>
        Assert.That(Edges([new BlockConfig("A", ["s1"]), new BlockConfig("B", [])], S(0, "A"), S(1, "B")).Keys, Is.EqualTo(new[] { 0 }));

    [Test]
    public void Track_with_no_block_beside_a_detected_one_is_a_boundary() =>
        Assert.That(Edges([new BlockConfig("A", ["s1"])], S(0, "A"), S(1, null)).Keys, Is.EqualTo(new[] { 0 }));

    [Test]
    public void No_tick_between_blocks_without_sensors() => // a layout with no detectors
        Assert.That(Edges([new BlockConfig("A", []), new BlockConfig("B", [])], S(0, "A"), S(1, "B")), Is.Empty);

    [Test]
    public void No_tick_inside_one_block() =>
        Assert.That(Edges([new BlockConfig("A", ["s1"])], S(0, "A"), S(1, "A"), S(2, "A")), Is.Empty);
}
