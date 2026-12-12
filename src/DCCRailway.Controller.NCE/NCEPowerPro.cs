using DCCRailway.Common.Types;
using DCCRailway.Controller.Attributes;
using DCCRailway.Controller.Controllers;
using Serilog;

namespace DCCRailway.Controller.NCE;

/// <summary>NCE PowerPro command station (serial). Same binary command set as the PowerCab.</summary>
[Controller("NCEPowerPro", "North Coast Engineering (NCE)", "PowerPro", "1.0")]
public class NcePowerPro(ILogger logger) : CommandStation(logger), ICommandStation {
    public override DCCAddress CreateAddress() => new();

    public override DCCAddress CreateAddress(int address, DCCAddressType type = DCCAddressType.Long) => new(address, type);
}
