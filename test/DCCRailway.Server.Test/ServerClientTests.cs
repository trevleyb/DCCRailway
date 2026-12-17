using System.Diagnostics;
using DCCRailway.Client;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;

namespace DCCRailway.Server.Test;

/// <summary><see cref="IRailwayServer"/> through <see cref="RailwayApiClient"/>: the calls only the server offers.</summary>
[TestFixture]
public class ServerClientTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static async Task<EventHistory> WaitForHistory(IRailwayServer client, Func<EventHistory, bool> done) {
        var watch = Stopwatch.StartNew();
        while (true) {
            var history = await client.EventHistoryAsync(null, 50, CancellationToken.None);
            if (done(history)) return history;
            if (watch.Elapsed > Wait) Assert.Fail("the history never held the event");
            await Task.Delay(20);
        }
    }

    [Test]
    public async Task The_history_comes_back_as_events_with_their_seq() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);

        await client.SetTurnoutAsync("t1", DCCTurnoutState.Thrown, CancellationToken.None);
        var history = await WaitForHistory(client, h => h.Events.Any(e => e.Event is TurnoutPositionChanged { TurnoutId: "t1", State: DCCTurnoutState.Thrown }));

        Assert.That(history.Events.Select(e => e.Seq), Is.Ordered.Ascending.And.All.GreaterThan(0));
        Assert.That(history.Latest, Is.GreaterThanOrEqualTo(history.Events[^1].Seq));
        var limited = await client.EventHistoryAsync(history.Events[^2].Seq, 1, CancellationToken.None);
        Assert.That(limited.Events.Single().Seq, Is.EqualTo(history.Events[^1].Seq));
    }

    [Test]
    public async Task A_client_with_a_name_sends_it_and_its_commands_carry_it() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None, clientName: "dcc").WaitAsync(Wait);

        await client.SetTurnoutAsync("t1", DCCTurnoutState.Thrown, CancellationToken.None);
        var history = await WaitForHistory(client, h => h.Events.Any(e => e.Event is TurnoutPositionChanged { TurnoutId: "t1", State: DCCTurnoutState.Thrown }));

        var position = history.Events.Last(e => e.Event is TurnoutPositionChanged { TurnoutId: "t1" }).Event;
        Assert.That(position.Cause, Is.EqualTo(new EventCause(EventCause.Client, "dcc")));
    }

    [Test]
    public async Task Ports_plugins_and_a_connection_test_come_back() {
        await using var server = await ServerFixture.StartAsync();
        server.RequestSeams.PortNames = () => ["/dev/tty.z", "/dev/tty.a"];
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);

        Assert.That(await client.SerialPortsAsync(CancellationToken.None), Is.EqualTo(new[] { "/dev/tty.a", "/dev/tty.z" }));
        Assert.That((await client.PluginsAsync(CancellationToken.None)).Single(p => p.Name == "Simulator").Simulator, Is.True);
        var reply = await client.TestConnectionAsync(new ConnectionConfig { Id = "try", Plugin = "Simulator" }, CancellationToken.None);
        Assert.That(reply.Ok, Is.True, reply.Message);
        Assert.That((await client.TestConnectionAsync(new ConnectionConfig { Id = "try", Plugin = "Nope" }, CancellationToken.None)).Ok, Is.False);
    }
}
