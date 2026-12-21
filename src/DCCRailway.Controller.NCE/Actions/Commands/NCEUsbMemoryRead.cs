using DCCRailway.Controller.Actions.Results;
using DCCRailway.Controller.Actions.Results.Abstract;
using DCCRailway.Controller.Adapters.Base;

namespace DCCRailway.Controller.NCE.Actions.Commands;

/// <summary>
/// Reads 1, 2 or 4 bytes from the USB board's memory pointer (0xB5 n), moving it on. The reply is returned as it came (its length and meaning are the caller's to judge);
/// run with <see cref="Send"/> on the connection's queue, not through the command station's command list (so no [Command] attribute: the command manager would want an interface).
/// </summary>
public sealed class NCEUsbMemoryRead : NCECommand {
    public byte Count { get; set; } = 1;

    /// <summary>Sends the command and returns the reply.</summary>
    public ICmdResult Send(IAdapter adapter) => Execute(adapter);

    protected override ICmdResult Execute(IAdapter adapter) {
        adapter.SendData([0xB5, Count], this);
        return CmdResult.Ok(adapter.RecvData(this) ?? []);
    }
}
