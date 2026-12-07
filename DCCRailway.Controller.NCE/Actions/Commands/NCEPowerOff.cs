using DCCRailway.Controller.Actions.Commands;
using DCCRailway.Controller.Actions.Results;
using DCCRailway.Controller.Adapters.Base;
using DCCRailway.Controller.Attributes;
using DCCRailway.Controller.NCE.Actions.Validators;

namespace DCCRailway.Controller.NCE.Actions.Commands;

/// <summary>Kill main track power (0x8B, per JMRI NceBinaryCommand; unverified against hardware).</summary>
[Command("PowerOff", "Switch track power off")]
public class NCEPowerOff : NCECommand, ICmdPowerSetOff {
    protected override ICmdResult Execute(IAdapter adapter) => SendAndReceive(adapter, new NCEStandardValidation(), 0x8B);

    public override string ToString() => "POWER OFF";
}
