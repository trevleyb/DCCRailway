using DCCRailway.Controller.Exceptions;
using DCCRailway.Controller.NCE.Adapters;
using Serilog.Core;

namespace DCCRailway.Controller.Test.Manufacturers.NCE;

/// <summary>A port that will not open says why in words a person reads on the Connections page.</summary>
[TestFixture]
public class SerialOpenMessageTests {
    [Test]
    public void A_port_that_is_not_there_says_to_check_the_cable() {
        var adapter = new NCEUSBSerial(Logger.None, "/dev/cu.dcc-test-not-there");

        var ex = Assert.Throws<AdapterException>(() => adapter.Connect());

        Assert.That(ex!.Message, Is.EqualTo("could not open /dev/cu.dcc-test-not-there: the port is not there (is the cable plugged in?)"));
    }

    [Test]
    public void No_port_says_to_choose_one() {
        var adapter = new NCEUSBSerial(Logger.None, "");

        var ex = Assert.Throws<AdapterException>(() => adapter.Connect());

        Assert.That(ex!.Message, Is.EqualTo("no port chosen"));
    }
}
