using System.Text.Json;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.NCE.Connections;
using DCCRailway.Service.Config;
using Serilog.Core;

namespace DCCRailway.Service.Test.Config;

/// <summary>
/// A key in a connection's <c>settings</c> that its plugin does not read (a misspelling: <c>"aius"</c>) is ignored, so the
/// checker says so (deferred minor of the command station plugins review).
/// </summary>
[TestFixture]
public class UnknownSettingsTests {
    private static ConnectionPluginRegistry Plugins() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(NcePowerCabFactory));
        return r;
    }

    private static RailwayConfig Layout(object settings) => new() {
        Connections = [new ConnectionConfig { Id = "nce", Plugin = "NCEPowerCab", Settings = JsonSerializer.SerializeToElement(settings) }]
    };

    [Test]
    public void A_key_the_plugin_does_not_read_is_a_warning() {
        var result = ConfigValidator.Check(Layout(new { port = "/dev/cu.a", aius = new[] { new { cab = 6 } } }), Plugins());

        Assert.That(result.Errors, Is.Empty);
        Assert.That(result.Warnings, Does.Contain("connection 'nce': settings: 'aius' is not one of its settings, and is ignored"));
    }

    [Test]
    public void Keys_it_reads_in_any_case_are_not_warned_about() {
        var result = ConfigValidator.Check(Layout(new { Port = "/dev/cu.a", adapter = "NCEUSBSerial", baud = 9600, timeoutMs = 2000,
            aiu = new[] { new { cab = 6 } }, aiuAllowedCabs = new[] { 6 } }), Plugins());

        Assert.That(result.Warnings.Where(w => w.Contains("is not one of its settings")), Is.Empty);
    }

    [Test]
    public void A_key_inside_an_aiu_that_is_not_read_is_a_warning_too() {
        var result = ConfigValidator.Check(Layout(new { port = "/dev/cu.a", aiu = new[] { new { cab = 6, interval = 250 } }, aiuAllowedCabs = new[] { 6 } }), Plugins());

        Assert.That(result.Warnings, Does.Contain("connection 'nce': settings: 'aiu[0].interval' is not one of its settings, and is ignored"));
    }
}
