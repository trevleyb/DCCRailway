using System.Text.Json;
using System.Text.Json.Nodes;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Events;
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

    [Test]
    public void A_cause_round_trips_and_is_left_out_when_null() {
        var caused = new TurnoutPositionChanged("t1", DCCTurnoutState.Thrown, TurnoutSource.Command) { Cause = new EventCause(EventCause.Route, "A-to-B") };
        var json = ApiJson.Event(caused, 7);
        Assert.That(JsonNode.Parse(json)!["cause"]!.ToJsonString(), Is.EqualTo("""{"kind":"route","id":"A-to-B"}"""));
        Assert.That(ApiJson.ParseEvent(json)!.Cause, Is.EqualTo(caused.Cause));

        var plain = ApiJson.Event(new TurnoutPositionChanged("t1", DCCTurnoutState.Thrown, TurnoutSource.Command), 8);
        Assert.That(JsonNode.Parse(plain)!.AsObject().ContainsKey("cause"), Is.False);
        Assert.That(ApiJson.ParseEvent(plain)!.Cause, Is.Null);
    }
}
