using DCCRailway.Controller.Actions.Results;
using DCCRailway.Controller.Actions.Results.Abstract;
using DCCRailway.Controller.Actions.Validators;

namespace DCCRailway.Controller.NCE.Actions.Validators;

public class NCEDataReadValidation : IResultValidation {
    /// <summary>The meaning of a lone <c>'0'</c>: the command station will not do it now, or at all.</summary>
    public const string NotInProgrammingMode = "Command not supported or not in Programming Track mode.";

    public ICmdResult Validate(byte[]? data) {
        return data?.Length switch {
            0 => CmdResult.Fail(data!, "Unexpected data returned and not processed. Expected 2 Bytes."),
            1 => data[0] switch {
                (byte)'0' => CmdResult.Fail(NotInProgrammingMode),
                (byte)'3' => CmdResult.Fail("Data provided is out of range."),
                _         => CmdResult.Fail(data!, "Unknown response from the NCE CommandStation.")
            },
            2 => data[1] switch {
                (byte)'0' => CmdResult.Fail(NotInProgrammingMode),
                (byte)'3' => CmdResult.Fail("Data provided is out of range."),
                (byte)'!' => CmdResult.Ok(data!),
                _         => CmdResult.Fail(data!, "Unknown response from the NCE CommandStation.")
            },
            _ => CmdResult.Fail(data!, "Unknown response from the NCE CommandStation.")
        } ?? CmdResult.Fail("No data returned from the command execution.");
    }
}