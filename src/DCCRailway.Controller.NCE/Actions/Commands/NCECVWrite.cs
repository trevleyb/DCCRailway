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

[Command("CVWrite", "Write a value to a CV on a Loco")]
public class NCECVWrite : NCECommand, ICmdCVWrite, ICommand {
    /// <summary>For the command station, which creates commands without arguments.</summary>
    public NCECVWrite() { }

    public NCECVWrite(int cv, byte value) {
        CV    = cv;
        Value = value;
    }

    public DCCProgrammingMode ProgrammingMode { get; set; } = DCCProgrammingMode.Direct;
    public int                CV              { get; set; }
    public byte               Value           { get; set; }
    public DCCAddress         Address         { get; set; }

    protected override ICmdResult Execute(IAdapter adapter) {
        byte command = ProgrammingMode switch {
            DCCProgrammingMode.Direct   => 0xA8,
            DCCProgrammingMode.Paged    => 0xA0,
            DCCProgrammingMode.Register => 0xA6,
            _                           => throw new UnsupportedCommandException("Invalid CV access type provided.")
        };

        // The command byte goes first, then the CV high and low bytes and the value; the reply is a single '!'.
        var cv = CV.ToByteArray();
        return SendAndReceive(adapter, new NCEStandardValidation(), [command, cv[0], cv[1], Value]);
    }

    public override string ToString() {
        return $"WRITE CV ({CV}={Value}/{ProgrammingMode})";
    }
}