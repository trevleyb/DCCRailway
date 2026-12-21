using DCCRailway.Controller.Actions.Results;
using DCCRailway.Controller.Actions.Results.Abstract;
using DCCRailway.Controller.Adapters.Base;

namespace DCCRailway.Controller.NCE.Actions.Commands;

/// <summary>
/// Reads 16 bytes of the command station's memory (0x8F hi lo). The reply is returned as it came (its length and meaning are the caller's to judge);
/// run with <see cref="Send"/> on the connection's queue, not through the command station's command list (so no [Command] attribute: the command manager would want an interface).
/// </summary>
public sealed class NCEReadMemory16 : NCECommand {
    public int Address { get; set; }

    /// <summary>Sends the command and returns the reply.</summary>
    public ICmdResult Send(IAdapter adapter) => Execute(adapter);

    protected override ICmdResult Execute(IAdapter adapter) {
        adapter.SendData([0x8F, (byte)(Address >> 8), (byte)Address], this);
        return CmdResult.Ok(adapter.RecvData(this) ?? []);
    }
}
