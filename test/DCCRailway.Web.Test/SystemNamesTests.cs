using DCCRailway.Web.State;

namespace DCCRailway.Web.Test;

[TestFixture]
public class SystemNamesTests {
    [TestCase("NCEPowerCab", "NCE Power Cab")]
    [TestCase("NCEPowerPro", "NCE Power Pro")]
    [TestCase("NCEPacketAnalyser", "NCE Packet Analyser")]
    [TestCase("Simulator", "Simulator")]
    [TestCase("My Station", "My Station")]
    [TestCase("DCCEX", "DCC-EX")]
    [TestCase("DigitraxLocoNet", "Digitrax LocoNet")]
    [TestCase("LenzXpressNet", "Lenz XpressNet")]
    [TestCase("EsuECoS", "ESU ECoS")]
    [TestCase("MarklinCS", "Märklin Central Station")]
    public void A_plugin_is_spelled_out(string plugin, string shown) => Assert.That(SystemNames.Plugin(plugin), Is.EqualTo(shown));

    [TestCase("NCEUSBSerial", "USB")]
    [TestCase("NCESerial", "serial")]
    public void An_adapter_is_named_by_its_link(string adapter, string shown) => Assert.That(SystemNames.Adapter(adapter), Is.EqualTo(shown));
}
