using DCCRailway.Controller.Actions.Commands;
using DCCRailway.Controller.Actions.Results;
using DCCRailway.Controller.Adapters.Base;
using DCCRailway.Controller.Attributes;
using DCCRailway.Controller.NCE.Actions.Validators;

namespace DCCRailway.Controller.NCE.Actions.Commands;

/// <summary>Enable main track power (0x89, per JMRI NceBinaryCommand; unverified against hardware).</summary>
[Command("PowerOn", "Switch track power on")]
public class NCEPowerOn : NCECommand, ICmdPowerSetOn {
    protected override ICmdResult Execute(IAdapter adapter) => SendAndReceive(adapter, new NCEStandardValidation(), 0x89);

    public override string ToString() => "POWER ON";
}
