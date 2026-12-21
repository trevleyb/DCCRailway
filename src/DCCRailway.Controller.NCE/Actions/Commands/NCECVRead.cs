using DCCRailway.Common.Helpers;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Actions;
using DCCRailway.Controller.Actions.Commands;
using DCCRailway.Controller.Actions.Results;
using DCCRailway.Controller.Adapters.Base;
using DCCRailway.Controller.Attributes;
using DCCRailway.Controller.Exceptions;
using DCCRailway.Controller.NCE.Actions.Validators;

namespace DCCRailway.Controller.NCE.Actions.Commands;

[Command("CVRead", "Read a CV from a Loco")]
public class NCECVRead : NCECommand, ICmdCVRead, ICommand {
    /// <summary>For the command station, which creates commands without arguments.</summary>
    public NCECVRead() { }

    public NCECVRead(int cv) {
        CV = cv;
    }

    public DCCProgrammingMode ProgrammingMode { get; set; } = DCCProgrammingMode.Direct;
    public int                CV              { get; set; }
    public DCCAddress         Address         { get; set; }

    protected override ICmdResult Execute(IAdapter adapter) {
        byte command = ProgrammingMode switch {
            DCCProgrammingMode.Direct   => 0xA9,
            DCCProgrammingMode.Paged    => 0xA1,
            DCCProgrammingMode.Register => 0xA7,
            _                           => throw new UnsupportedCommandException("Invalid CV access type provided.")
        };

        // The command byte goes first, then the CV high and low bytes; the reply is the value then '!'.
        var cv = CV.ToByteArray();
        return SendAndReceive(adapter, new NCEDataReadValidation(), [command, cv[0], cv[1]]);
    }

    public override string ToString() {
        return $"READ CV ({CV}/{ProgrammingMode})";
    }
}