using System.Text.Json;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.NCE.Connections;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using Serilog.Core;

namespace DCCRailway.Service.Test.Config;

/// <summary>A listen-only connection (a packet analyser) hears one connection that can command, and nothing is put on it.</summary>
[TestFixture]
public class ListenOnlyConfigTests {
    private static ConnectionPluginRegistry Plugins() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(NcePowerCabFactory));
        r.Register(typeof(NcePacketAnalyserFactory));
        return r;
    }

    private static JsonElement Json(object o) => JsonSerializer.SerializeToElement(o, ApiJson.ConfigOptions);

    private static ConnectionConfig Nce(string id = "nce") => new() { Id = id, Plugin = "NCEPowerCab", Settings = Json(new { port = "/dev/tty.nce" }) };

    private static ConnectionConfig Analyser(string id = "pa", string? listensTo = "nce", string port = "/dev/tty.pa") =>
        new() { Id = id, Plugin = "NCEPacketAnalyser", Settings = Json(new { port, listensTo }) };

    private static RailwayConfig Layout(params ConnectionConfig[] connections) => new() {
        Connections = connections.Length > 0 ? connections : [Nce(), Analyser()]
    };

    private static IReadOnlyList<string> Errors(RailwayConfig c) => ConfigValidator.Validate(c, Plugins());

    [Test]
    public void A_good_analyser_passes() => Assert.That(Errors(Layout()), Is.Empty);

    [Test]
    public void It_must_hear_a_connection() =>
        Assert.That(Errors(Layout(Nce(), Analyser(listensTo: null))), Does.Contain("connection 'pa': choose the connection the analyser hears"));

    [Test]
    public void It_must_hear_a_known_connection() =>
        Assert.That(Errors(Layout(Nce(), Analyser(listensTo: "x"))), Does.Contain("connection 'pa': listens to unknown connection 'x'"));

    [Test]
    public void It_cannot_hear_itself() =>
        Assert.That(Errors(Layout(Nce(), Analyser(listensTo: "PA"))), Does.Contain("connection 'pa' cannot listen to itself"));

    [Test]
    public void It_cannot_hear_another_listener() =>
        Assert.That(Errors(Layout(Nce(), Analyser(), Analyser("pb", "pa", "/dev/tty.pb"))),
            Does.Contain("connection 'pb' cannot listen to 'pa', which only listens"));

    [Test]
    public void Nothing_can_be_put_on_it() {
        var c = Layout() with {
            Turnouts = [new TurnoutConfig("t1", "pa", 1)],
            Lights = [new LightConfig("l1", "pa", 2)],
            Sensors = [new SensorConfig("s1", "pa", 3, null)],
            Locos = [new LocoConfig("gp9", 9, "pa")],
            Signals = [new MastConfig("m1", "sys", [new HeadConfig("main", "accessory", "pa", 4, null, null)])]
        };

        var errors = Errors(c);

        Assert.That(errors, Is.SupersetOf(new[] {
            "turnout 't1': connection 'pa' only listens", "light 'l1': connection 'pa' only listens", "sensor 's1': connection 'pa' only listens",
            "loco 'gp9': connection 'pa' only listens", "signal 'm1': connection 'pa' only listens" }));
        Assert.That(errors, Has.None.Contains("'pa' does not support"), "one message for it, not two");
    }

    [Test]
    public void Renaming_the_heard_connection_rewrites_listensTo() {
        var next = ConfigEdits.Apply(Layout(), [new ConfigEdit.Rename(ConfigKind.Connections, "nce", "cab")]).Next;

        var pa = next.Connections.Single(c => c.Id == "pa");
        Assert.That(pa.Settings!.Value.GetProperty("listensTo").GetString(), Is.EqualTo("cab"));
        Assert.That(pa.Settings!.Value.GetProperty("port").GetString(), Is.EqualTo("/dev/tty.pa"), "the rest of the settings kept");
        Assert.That(Errors(next), Is.Empty);
    }
}
