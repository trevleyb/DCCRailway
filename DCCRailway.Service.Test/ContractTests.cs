using System.Text.Json;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Exceptions;
using DCCRailway.Controller.Connections.Services;

namespace DCCRailway.Service.Test;

[TestFixture]
public class ContractTests {
    [Test]
    public void ServiceNotSupported_MessageNamesConnectionAndService() {
        var ex = new ServiceNotSupportedException("sim", nameof(ILightService));
        Assert.That(ex.Message, Is.EqualTo("Connection 'sim' does not support lights"));
    }

    [Test]
    public void ConnectionUnavailable_MessageNamesState() {
        var ex = new ConnectionUnavailableException("nce", ConnectionState.Faulted, "port lost");
        Assert.That(ex.Message, Does.Contain("'nce'"));
        Assert.That(ex.Message, Does.Contain("Faulted"));
    }

    [Test]
    public void ConnectionConfig_DeserialisesFromJson() {
        const string json = """
            { "name": "nce", "plugin": "NCEPowerPro",
              "adapter": { "type": "NCESerial", "port": "/dev/tty.usbserial-1", "baud": 9600 },
              "pollers": [ { "type": "AIU", "cab": 4, "intervalMs": 250 } ],
              "stopOnDisconnect": true }
            """;
        var cfg = JsonSerializer.Deserialize<ConnectionConfig>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.That(cfg.Name, Is.EqualTo("nce"));
        Assert.That(cfg.Plugin, Is.EqualTo("NCEPowerPro"));
        Assert.That(cfg.Adapter!.Type, Is.EqualTo("NCESerial"));
        Assert.That(cfg.Pollers[0].Cab, Is.EqualTo(4));
        Assert.That(cfg.Pollers[0].IntervalMs, Is.EqualTo(250));
        Assert.That(cfg.StopOnDisconnect, Is.True);
    }
}
