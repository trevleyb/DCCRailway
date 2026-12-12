using DCCRailway.Controller.Actions.Commands;
using DCCRailway.Controller.Actions.Results;
using DCCRailway.Controller.Adapters.Base;
using DCCRailway.Controller.Attributes;
using DCCRailway.Controller.NCE.Actions.Validators;

namespace DCCRailway.Controller.NCE.Actions.Commands;

/// <summary>Read the 2-byte status of an AIU (0x9B, cab). Decode the result with AiuDecoder.</summary>
[Command("AIURead", "Read the status of an AIU")]
public class NCEAIURead : NCECommand, ICmdAiuRead {
    public byte Cab { get; set; }

    protected override ICmdResult Execute(IAdapter adapter) =>
        SendAndReceive(adapter, new NCESensorValidator(), new byte[] { 0x9B, Cab });

    public override string ToString() => $"AIU READ (cab {Cab})";
}
