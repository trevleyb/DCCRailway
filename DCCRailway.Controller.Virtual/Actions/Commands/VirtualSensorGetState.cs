using DCCRailway.Common.Types;
using DCCRailway.Controller.Actions.Commands;
using DCCRailway.Controller.Actions.Commands.Base;
using DCCRailway.Controller.Attributes;


namespace DCCRailway.Controller.Virtual.Actions.Commands;

[Command("SensorGetState", "Get the state of a given Sensor")]
public class VirtualSensorGetState : VirtualCommand, ICmdSensorGetState, IAccyCmd {
    public DCCAddress Address { get; set; }

    public override string ToString() {
        return $"GET SENSOR STATE ({Address.Address})";
    }
}