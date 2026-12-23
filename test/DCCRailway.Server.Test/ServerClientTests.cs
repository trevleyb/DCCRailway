using System.Diagnostics;
using DCCRailway.Client;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Programming;
using DCCRailway.Service;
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
    public async Task The_client_reads_definitions_and_keeps_copies() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);

        var decoders = await client.DecodersAsync(77, 11, CancellationToken.None).WaitAsync(Wait);
        var definition = await client.DecoderDefinitionAsync("Test_Works_Sounder:S2", CancellationToken.None).WaitAsync(Wait);
        var saved = await client.SaveCvSnapshotAsync("gp9", new CvSnapshotRequest([new CvValue(3, 12)], definition.Decoder.Id), CancellationToken.None).WaitAsync(Wait);
        var list = await client.CvSnapshotsAsync("gp9", CancellationToken.None).WaitAsync(Wait);
        var read = await client.CvSnapshotAsync("gp9", saved.Name, CancellationToken.None).WaitAsync(Wait);
        await client.DeleteCvSnapshotAsync("gp9", saved.Name, CancellationToken.None).WaitAsync(Wait);

        Assert.That(decoders.Decoders, Has.Count.EqualTo(3));
        Assert.That(definition.Settings.Select(s => s.Item), Does.Contain("Bell volume"));
        Assert.That(list.Single().Name, Is.EqualTo(saved.Name));
        Assert.That(read.Cvs, Is.EqualTo(new[] { new CvValue(3, 12) }));
        Assert.That(await client.CvSnapshotsAsync("gp9", CancellationToken.None).WaitAsync(Wait), Is.Empty);
        Assert.ThrowsAsync<UnknownEntityException>(() => client.DecoderDefinitionAsync("Nope:X", CancellationToken.None));
    }

    [Test]
    public async Task The_client_reads_and_writes_cvs() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);

        var written = await client.WriteCvsAsync([new CvValue(3, 7)], "sim", CancellationToken.None).WaitAsync(Wait);
        var read = await client.ReadCvsAsync([1, 3], "sim", CancellationToken.None).WaitAsync(Wait);

        Assert.That(written.Results.Single(), Is.EqualTo(new CvResult(3, 7, null)));
        Assert.That((read.Connection, read.Results.Select(r => r.Value)), Is.EqualTo(("sim", new byte?[] { 3, 7 })).Using<(string, IEnumerable<byte?>)>(
            (x, y) => x.Item1 == y.Item1 && x.Item2.SequenceEqual(y.Item2)));
    }

    [Test]
    public async Task The_client_hears_a_refusal_in_the_servers_words() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);
        await client.SetPowerAsync(false, "sim", CancellationToken.None).WaitAsync(Wait); // off, said (not known is other words)

        var ex = Assert.ThrowsAsync<InvalidOperationException>(() => client.WriteCvsOnMainAsync("gp9", [new CvValue(3, 9)], CancellationToken.None));

        Assert.That(ex!.Message, Does.StartWith("turn the power on"));
    }

    [Test]
    public async Task SetBlockTagAsync_sends_and_returns_the_tag() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);

        Assert.That(await client.SetBlockTagAsync("B", " 4472 ", CancellationToken.None), Is.EqualTo("4472"));
        Assert.That(client.Snapshot().Blocks.Single(b => b.Id == "B").Tag, Is.EqualTo("4472"), "a command returns once the mirror has caught up");
        Assert.That(await client.SetBlockTagAsync("B", null, CancellationToken.None), Is.Null);
        Assert.That(client.Snapshot().Blocks.Single(b => b.Id == "B").Tag, Is.Null);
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
    // ---- throttle sessions

    /// <summary>Polls <paramref name="read"/> until <paramref name="done"/>, failing after <see cref="Wait"/>.</summary>
    private static async Task<T> Eventually<T>(Func<T> read, Func<T, bool> done, string what) {
        var watch = Stopwatch.StartNew();
        while (true) {
            var value = read();
            if (done(value)) return value;
            if (watch.Elapsed > Wait) Assert.Fail($"never: {what}");
            await Task.Delay(20);
        }
    }

    [Test]
    public async Task The_client_opens_beats_takes_drives_releases_and_ends() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);

        var opened = await client.OpenThrottleAsync("Trevor's phone", CancellationToken.None);
        Assert.That((opened.Name, opened.HeartbeatMs, opened.GraceMs, opened.Session.Length), Is.EqualTo(("Trevor's phone", 1000, 3000, 32)));
        Assert.That(await client.ThrottleHeartbeatAsync(opened.Session, CancellationToken.None), Is.True);

        var held = await client.TakeLocoAsync(opened.Session, "gp9", CancellationToken.None);
        Assert.That(held.Locos, Is.EqualTo(new[] { "gp9" }));
        await client.ThrottleSpeedAsync(opened.Session, "gp9", 30, "rev", CancellationToken.None);
        Assert.That(client.Snapshot().Locos.Single(l => l.Id == "gp9").Speed, Is.EqualTo(30), "a command returns once the mirror has caught up");
        await client.ThrottleDriveAsync(opened.Session, "gp9", 60, null, 5, "full", CancellationToken.None); // R7a
        Assert.That(server.Store.Service.Motion("gp9")?.Brake, Is.EqualTo(DCCRailway.Service.Throttles.BrakePosition.Full));
        await client.ThrottleFunctionAsync(opened.Session, "gp9", 0, true, CancellationToken.None);
        Assert.That(client.Snapshot().Locos.Single(l => l.Id == "gp9").Functions![0], Is.True);
        await client.ThrottleStopAsync(opened.Session, "gp9", CancellationToken.None);
        Assert.That(client.Snapshot().Locos.Single(l => l.Id == "gp9").Speed, Is.EqualTo(0));
        Assert.That((await client.ThrottlesAsync(CancellationToken.None)).Single().Locos, Is.EqualTo(new[] { "gp9" }));

        var refused = Assert.ThrowsAsync<InvalidOperationException>(() => client.ThrottleSpeedAsync(opened.Session, "switcher", 5, null, CancellationToken.None))!;
        Assert.That(refused.Message, Is.EqualTo("throttle 'Trevor's phone' does not hold loco 'switcher'; take it first"));
        Assert.That((await client.ReleaseLocoAsync(opened.Session, "gp9", CancellationToken.None)).Locos, Is.Empty);

        await client.EndThrottleAsync(opened.Session, CancellationToken.None);
        Assert.That(await client.ThrottlesAsync(CancellationToken.None), Is.Empty);
        Assert.ThrowsAsync<DCCRailway.Service.ThrottleEndedException>(() => client.TakeLocoAsync(opened.Session, "gp9", CancellationToken.None));
    }

    [Test]
    public async Task A_beat_for_an_ended_session_says_it_was_ended_and_for_an_unknown_one_is_false() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);
        var opened = await client.OpenThrottleAsync("cab", CancellationToken.None);

        await client.EndThrottleAsync(opened.Session, CancellationToken.None);

        var ended = Assert.ThrowsAsync<DCCRailway.Service.ThrottleEndedException>(() => client.ThrottleHeartbeatAsync(opened.Session, CancellationToken.None));
        Assert.That(ended!.Message, Is.EqualTo($"throttle session '{opened.Session}' was ended; open a new one to drive again"));
        Assert.That(await client.ThrottleHeartbeatAsync("0123456789abcdef0123456789abcdef", CancellationToken.None), Is.False);
    }

    [Test]
    public async Task The_mirror_follows_sessions_from_the_stream() {
        await using var server = await ServerFixture.StartAsync();
        await using var driver = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);
        await using var watcher = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);
        Assert.That(ThrottleHolders.Of(watcher.Snapshot(), "gp9"), Is.Empty);

        var opened = await driver.OpenThrottleAsync("visitor", CancellationToken.None);
        await driver.TakeLocoAsync(opened.Session, "gp9", CancellationToken.None);

        var holders = await Eventually(() => ThrottleHolders.Of(watcher.Snapshot(), "gp9"), h => h.Count == 1, "the watcher sees the holder");
        Assert.That((holders[0].Session, holders[0].Name), Is.EqualTo((opened.Session, "visitor")));
        Assert.That(ThrottleHolders.Of(watcher.Snapshot(), "switcher"), Is.Empty);

        await driver.EndThrottleAsync(opened.Session, CancellationToken.None);
        await Eventually(() => watcher.Snapshot().Throttles, t => t is null or { Count: 0 }, "the ended session leaves the mirror");
        await using var late = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);
        var again = await driver.OpenThrottleAsync("again", CancellationToken.None);
        await driver.TakeLocoAsync(again.Session, "switcher", CancellationToken.None);
        await using var fresh = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);
        Assert.That(ThrottleHolders.Of(fresh.Snapshot(), "switcher").Single().Name, Is.EqualTo("again"), "a snapshot carries the sessions too");
    }

    [Test]
    public async Task A_file_comes_back_as_a_proposal_and_a_bad_one_as_the_servers_reason() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);
        var file = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures", "ChelseaAndBalmain.json"));

        var proposal = await client.ProposeImportAsync("dcc-panel", file, "sim", CancellationToken.None);
        Assert.That(proposal.Items, Has.Count.EqualTo(208));
        Assert.That(async () => await client.ProposeImportAsync("dcc-panel", "nope"u8.ToArray(), "sim", CancellationToken.None),
            Throws.TypeOf<InvalidOperationException>().With.Message.StartsWith("not a DCCPanelController file"));
        Assert.That(async () => await client.ProposeImportAsync("dcc-panel", file, null, CancellationToken.None),
            Throws.TypeOf<InvalidOperationException>().With.Message.EqualTo("choose a connection: this layout has several"));
    }

    [Test]
    public async Task The_export_comes_back_with_its_file_name() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);

        var (name, bytes) = await client.ExportConfigAsync(CancellationToken.None);
        Assert.That(name, Does.Match(@"^layout-\d{8}-\d{4}\.zip$"));
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(bytes));
        Assert.That(zip.Entries.Select(e => e.FullName), Does.Contain("turnouts.json"));
    }

    [Test]
    public async Task The_client_calls_a_plugin_endpoint() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);

        var reply = await client.PluginCallAsync(HttpMethod.Get, "api/connections/sim/simulator/cab-bus", null, CancellationToken.None).WaitAsync(Wait);

        Assert.That(reply.GetProperty("devices").GetArrayLength(), Is.EqualTo(4));
        Assert.ThrowsAsync<ArgumentException>(() => client.PluginCallAsync(HttpMethod.Get, "api/locos", null, CancellationToken.None));
        Assert.ThrowsAsync<UnknownEntityException>(() => client.PluginCallAsync(HttpMethod.Get, "api/connections/nope/simulator/cab-bus", null, CancellationToken.None));
    }
}
