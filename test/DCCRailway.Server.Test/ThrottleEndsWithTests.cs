using System.Diagnostics;
using DCCRailway.Client;
using DCCRailway.Service.Api;

namespace DCCRailway.Server.Test;

/// <summary>
/// Phase 2A ends with this: two throttles on the throttle port share a loco, each sees the other's changes, and the loco
/// stops only when both have gone quiet. Real time: the grace is 3 s and the check every 0.5 s, so 4 s bounds a lapse.
/// </summary>
[TestFixture]
public class ThrottleEndsWithTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LapseBound = TimeSpan.FromSeconds(4);

    private static async Task Eventually(Func<bool> done, string what, TimeSpan? within = null) {
        var watch = Stopwatch.StartNew();
        while (!done()) {
            if (watch.Elapsed > (within ?? Wait)) Assert.Fail($"never within {(within ?? Wait).TotalSeconds} s: {what}");
            await Task.Delay(20);
        }
    }

    /// <summary>Beats for <paramref name="session"/> every second until cancelled, as a throttle page does.</summary>
    private static async Task BeatAsync(RailwayApiClient client, string session, CancellationToken ct) {
        try {
            while (!ct.IsCancellationRequested) {
                await client.ThrottleHeartbeatAsync(session, ct);
                await Task.Delay(TimeSpan.FromSeconds(1), ct);
            }
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            // stopped
        }
    }

    private static int? SpeedOf(RailwayApiClient client, string loco) => client.Snapshot().Locos.Single(l => l.Id == loco).Speed;

    [Test]
    public async Task Two_clients_on_the_throttle_port_share_a_loco_and_it_stops_when_both_go_quiet() {
        await using var server = await ServerFixture.StartAsync(throttle: true);
        await using var a = await RailwayApiClient.ConnectAsync(server.ThrottleAddress!, null, CancellationToken.None).WaitAsync(Wait);
        await using var b = await RailwayApiClient.ConnectAsync(server.ThrottleAddress!, null, CancellationToken.None).WaitAsync(Wait);
        var loco = a.Snapshot().Config.Locos[0].Id;

        var sa = (await a.OpenThrottleAsync("A", CancellationToken.None)).Session;
        var sb = (await b.OpenThrottleAsync("B", CancellationToken.None)).Session;
        await a.TakeLocoAsync(sa, loco, CancellationToken.None);
        await b.TakeLocoAsync(sb, loco, CancellationToken.None);
        using var beatA = new CancellationTokenSource();
        using var beatB = new CancellationTokenSource();
        var loopA = BeatAsync(a, sa, beatA.Token);
        var loopB = BeatAsync(b, sb, beatB.Token);
        try {
            await a.ThrottleSpeedAsync(sa, loco, 40, null, CancellationToken.None);
            await Eventually(() => SpeedOf(b, loco) == 40, "B sees A's 40", TimeSpan.FromSeconds(2));
            await b.ThrottleSpeedAsync(sb, loco, 10, null, CancellationToken.None);
            await Eventually(() => SpeedOf(a, loco) == 10, "A sees B's 10");
            await Eventually(() => ThrottleHolders.Of(a.Snapshot(), loco).Count == 2, "both hold it");

            await beatA.CancelAsync();
            await loopA;
            await Eventually(() => ThrottleHolders.Of(b.Snapshot(), loco).Select(h => h.Name).SequenceEqual(["B"]), "A's session lapses", LapseBound);
            Assert.That(SpeedOf(b, loco), Is.EqualTo(10), "B still holds it: A going quiet stops nothing");

            await beatB.CancelAsync();
            await loopB;
            await Eventually(() => SpeedOf(a, loco) == 0 && SpeedOf(b, loco) == 0, "the loco stops once nobody holds it", LapseBound);
            await Eventually(() => a.Snapshot().Throttles is null or { Count: 0 } && b.Snapshot().Throttles is null or { Count: 0 }, "no session is left");
        } finally {
            await beatA.CancelAsync();
            await beatB.CancelAsync();
            await Task.WhenAll(loopA, loopB);
        }
    }
}
