using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Test.Fakes;
using Serilog.Core;

namespace DCCRailway.Service.Test.Api;

/// <summary>
/// Every sensor number the server has heard is in the snapshot, set up as a sensor or not, so the AIU view can show an input
/// that is wired but not yet set up (Trevor, 2026-12-23).
/// </summary>
[TestFixture]
public class SensorReadingsTests {
    private static RailwayService NewService() =>
        new(new RailwayConfig(), new ConnectionPluginRegistry(Logger.None), Logger.None, new CountingTimeProvider());

    [Test]
    public async Task A_snapshot_carries_a_reading_for_a_sensor_number_not_set_up() {
        await using var svc = NewService();
        svc.State.Apply(new SensorChanged("NCE PowerCab", 81, true));
        svc.State.Apply(new SensorChanged("NCE PowerCab", 82, false));

        var readings = RailwaySnapshots.Of(svc, 0).Readings;

        Assert.That(readings, Is.Not.Null);
        Assert.That(readings!.Select(r => (r.Connection.ToLowerInvariant(), r.Number, r.Active)),
            Is.EquivalentTo(new[] { ("nce powercab", 81, (bool?)true), ("nce powercab", 82, (bool?)false) }));
    }

    [Test]
    public async Task A_snapshot_with_no_readings_leaves_them_out() {
        await using var svc = NewService();
        Assert.That(RailwaySnapshots.Of(svc, 0).Readings, Is.Null);
    }
}
