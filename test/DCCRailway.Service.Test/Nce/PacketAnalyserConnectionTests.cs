using System.Text.Json;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Controller.NCE.Api;
using DCCRailway.Controller.NCE.Connections;
using Microsoft.Extensions.Time.Testing;
using Serilog.Core;

namespace DCCRailway.Service.Test.Nce;

/// <summary>A port that says what the test puts in it and keeps what was written.</summary>
internal sealed class FakeAnalyserPort : IAnalyserPort {
    private readonly Queue<string> _waiting = new();
    private readonly List<string> _written = [];
    public Exception? ReadFails { get; set; }
    public bool Opened { get; private set; }

    public void Say(string text) { lock (_waiting) _waiting.Enqueue(text); }
    public string[] Written { get { lock (_written) return _written.ToArray(); } }

    public void Open() => Opened = true;
    public void Write(string text) { lock (_written) _written.Add(text); }

    public string ReadAvailable() {
        if (ReadFails is { } ex) throw ex;
        lock (_waiting) return _waiting.Count > 0 ? _waiting.Dequeue() : "";
    }

    public void Dispose() => Opened = false;
}

[TestFixture]
public class PacketAnalyserConnectionTests {
    private static ConnectionConfig Config(object? settings = null) => new() {
        Id = "pa", Plugin = "NCEPacketAnalyser",
        Settings = JsonSerializer.SerializeToElement(settings ?? new { port = "/dev/tty.analyser", listensTo = "nce" })
    };

    private static (NcePacketAnalyserConnection Conn, FakeAnalyserPort Port, FakeTimeProvider Time, List<RailwayEvent> Events) Make() {
        var port = new FakeAnalyserPort();
        var time = new FakeTimeProvider();
        var conn = new NcePacketAnalyserConnection(Config(), Logger.None, () => port, time);
        var events = new List<RailwayEvent>();
        conn.EventRaised += (_, e) => { lock (events) events.Add(e); };
        return (conn, port, time, events);
    }

    /// <summary>Moves the fake clock 50 ms at a time until <paramref name="done"/>, or fails after 30 s of fake time.</summary>
    private static async Task Pump(FakeTimeProvider time, Func<bool> done, string because) {
        for (var i = 0; i < 600 && !done(); i++) {
            await Task.Delay(1);
            time.Advance(TimeSpan.FromMilliseconds(50));
        }
        await Task.Delay(5);
        Assert.That(done(), Is.True, because);
    }

    private static async Task Connect(NcePacketAnalyserConnection conn, FakeTimeProvider time) {
        var connecting = conn.ConnectAsync();
        await Pump(time, () => connecting.IsCompleted, "connected");
        await connecting;
    }

    [Test]
    public async Task Connecting_sends_the_set_up_commands() {
        var (conn, port, time, _) = Make();
        await using var _c = conn;

        await Connect(conn, time);
        string[] each = ["H2", "A+", "I-", "L+", "R-", "S+"];
        await Pump(time, () => port.Written.Length == 120, "the whole set-up sent");

        Assert.That(port.Written, Is.EqualTo(each.SelectMany(c => Enumerable.Repeat(c, 20)).ToArray()));
        Assert.That(conn.State, Is.EqualTo(ConnectionState.Connected));
    }

    [Test] // final review: the 6 s set-up held up the 5 s connection test and the server's start
    public async Task Connecting_does_not_wait_for_the_set_up() {
        var (conn, _, time, _) = Make();
        await using var _c = conn;

        var connecting = conn.ConnectAsync();
        var quick = await Task.WhenAny(connecting, Task.Delay(TimeSpan.FromSeconds(2))) == connecting;
        await Pump(time, () => connecting.IsCompleted, "connected in the end"); // lets a waiting set-up finish, so disposal does not hang

        Assert.That(quick, Is.True, "connected before any of the set-up's waits");
    }

    [Test]
    public async Task What_the_port_says_is_raised() {
        var (conn, port, time, events) = Make();
        await using var _c = conn;
        await Connect(conn, time);

        port.Say("81 F8 79\r\n");

        await Pump(time, () => { lock (events) return events.OfType<AccessoryHeard>().Any(); }, "heard");
        Assert.That(events.OfType<AccessoryHeard>().Single(), Is.EqualTo(new AccessoryHeard("pa", 1, DCCTurnoutState.Thrown)).Using<AccessoryHeard>(Same));
    }

    private static bool Same(AccessoryHeard a, AccessoryHeard b) => (a.Connection, a.Address, a.State) == (b.Connection, b.Address, b.State);

    [Test]
    public async Task A_lost_port_faults_the_connection() {
        var (conn, port, time, _) = Make();
        await using var _c = conn;
        await Connect(conn, time);

        port.ReadFails = new IOException("the analyser was unplugged");

        await Pump(time, () => conn.State == ConnectionState.Faulted, "faulted");
        Assert.That(conn.State, Is.EqualTo(ConnectionState.Faulted));
    }

    [Test]
    public async Task Reconnecting_forgets_what_was_heard() {
        var (conn, port, time, events) = Make();
        await using var _c = conn;
        await Connect(conn, time);
        port.Say("81 F8 79\r\n");
        await Pump(time, () => { lock (events) return events.OfType<AccessoryHeard>().Count() == 1; }, "heard once");

        port.ReadFails = new IOException("gone");
        await Pump(time, () => conn.State == ConnectionState.Faulted, "faulted");
        port.ReadFails = null;
        await Pump(time, () => conn.State == ConnectionState.Connected, "back");
        port.Say("81 F8 79\r\n");

        await Pump(time, () => { lock (events) return events.OfType<AccessoryHeard>().Count() == 2; }, "heard again after the loss");
    }

    [Test]
    public async Task It_offers_no_services() {
        var (conn, _, time, _) = Make();
        await using var _c = conn;
        await Connect(conn, time);

        Assert.That(conn.Services, Is.Empty);
        Assert.That(conn.TryGetService<ITurnoutService>(out _), Is.False);
    }

    [Test]
    public void Settings_problems() {
        var none = NcePacketAnalyserSettings.Read(Config(new { baud = 0 }));
        Assert.That(none.Problems(), Is.EqualTo(new[] {
            "choose the port the analyser is on", "the speed must be more than 0 baud, got 0", "choose the connection the analyser hears" }));

        var good = NcePacketAnalyserSettings.Read(Config());
        Assert.That((good.Problems().Count, good.Holds, good.Baud, good.ListensTo), Is.EqualTo((0, "/dev/tty.analyser", 9600, "nce")));
        Assert.That(good.Summary, Is.EqualTo("packet analyser on /dev/tty.analyser at 9600 baud, hears nce"));
    }

    [Test]
    public void The_plugin_is_listen_only() {
        var registry = new ConnectionPluginRegistry(Logger.None);
        registry.Register(typeof(NcePacketAnalyserFactory));

        var plugin = registry.Plugins.Single();

        Assert.That((plugin.Name, plugin.ListenOnly, plugin.Services.Count), Is.EqualTo(("NCEPacketAnalyser", true, 0)));
        Assert.That(plugin.Aliases, Is.EqualTo(new[] { "PacketAnalyser" }));
        Assert.That(plugin.Adapters, Is.EqualTo(new[] { "Serial" }));
    }
}
