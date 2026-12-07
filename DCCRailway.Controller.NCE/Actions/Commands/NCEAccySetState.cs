using DCCRailway.Common.Helpers;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Actions.Commands;
using DCCRailway.Controller.Actions.Commands.Base;
using DCCRailway.Controller.Actions.Results;
using DCCRailway.Controller.Adapters.Base;
using DCCRailway.Controller.Attributes;
using DCCRailway.Controller.NCE.Actions.Validators;

namespace DCCRailway.Controller.NCE.Actions.Commands;

[Command("AccySetState", "Set the state of an Accessory")]
public class NCEAccySetState : NCECommand, ICmdAccySetState, IAccyCmd {
    public NCEAccySetState() { }

    public NCEAccySetState(DCCAccessoryState state = DCCAccessoryState.Normal) {
        State = state;
    }

    public DCCAddress        Address { get; set; }
    public DCCAccessoryState State   { get; set; }

    protected override ICmdResult Execute(IAdapter adapter) {
        var cmd = new byte[] { 0xAD };                                             // Command is 0xAD
        cmd = cmd.AddToArray(Address.AddressBytes);                                // Add the high and low bytes of the Address
        // NCE: 0x03 = normal (Off/Closed/Normal = 0), 0x04 = reverse (On/Thrown/Reversed = 1). Switch on the numeric value.
        cmd = cmd.AddToArray((byte)((int)State == 0 ? 0x03 : 0x04));
        cmd = cmd.AddToArray(0);                                                   // Accessory always has a data of 0x00
        return SendAndReceive(adapter, new NCEStandardValidation(), cmd);
    }

    public override string ToString() {
        return $"ACCY STATE ({Address} = {State})";
    }
}