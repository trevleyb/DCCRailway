using System.Diagnostics;
using DCCRailway.Client;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;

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

    [Test]
    public async Task The_settings_come_back_with_the_port() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);
        var config = server.Store.Config;

        var settings = await client.SettingsAsync(CancellationToken.None);

        Assert.That(settings, Is.EqualTo(new SettingsBody(config.Name, config.DefaultThrottleConnection, config.RouteStepMs, config.Port)));
    }

    [Test]
    public async Task A_picture_is_set_read_back_and_removed() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);
        var loco = server.Store.Config.Locos[0].Id;
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3];

        Assert.That(await client.LocoImageAsync(loco, CancellationToken.None), Is.Null);
        var set = await client.SetLocoImageAsync(loco, png, "image/png", CancellationToken.None);
        Assert.That(set.Image, Does.StartWith("images/locos/"));
        Assert.That(await client.LocoImageAsync(loco, CancellationToken.None), Is.EqualTo(png));
        Assert.That((await client.RemoveLocoImageAsync(loco, CancellationToken.None)).Image, Is.Null);
        Assert.That(() => client.SetLocoImageAsync(loco, png, "text/plain", CancellationToken.None), Throws.InvalidOperationException);
        Assert.That(() => client.SetLocoImageAsync("nope", png, "image/png", CancellationToken.None),
            Throws.InvalidOperationException.With.Message.Contains("nope"));
    }
}
