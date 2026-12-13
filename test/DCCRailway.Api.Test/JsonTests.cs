using System.Text.Json;
using System.Text.Json.Nodes;
using DCCRailway.Service.Api;

namespace DCCRailway.Api.Test;

/// <summary>
/// <c>Fixtures/snapshot.json</c> is <c>GET /api/state</c> of the demo layout, saved before the wire types moved here: the
/// wire format they must keep.
/// </summary>
public class JsonTests {
    // The snapshot survives a round trip with only the Api assembly loaded.
    [Test]
    public void Snapshot_round_trips() {
        var json = File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "snapshot.json"));
        var snapshot = JsonSerializer.Deserialize<RailwaySnapshot>(json, ApiJson.Options)!;
        Assert.That(snapshot.Turnouts, Is.Not.Empty);
        Assert.That(JsonNode.DeepEquals(JsonNode.Parse(JsonSerializer.Serialize(snapshot, ApiJson.Options)), JsonNode.Parse(json)), Is.True);
    }
}
