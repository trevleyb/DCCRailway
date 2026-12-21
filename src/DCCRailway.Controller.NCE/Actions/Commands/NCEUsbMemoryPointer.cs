using DCCRailway.Controller.Actions.Results;
using DCCRailway.Controller.Actions.Results.Abstract;
using DCCRailway.Controller.Adapters.Base;

namespace DCCRailway.Controller.NCE.Actions.Commands;

/// <summary>
/// Points the USB board's memory reads at a cab's page (0xB3 cab offset): '!' done, '0' refused. The reply is returned as it came (its length and meaning are the caller's to judge);
/// run with <see cref="Send"/> on the connection's queue, not through the command station's command list (so no [Command] attribute: the command manager would want an interface).
/// </summary>
public sealed class NCEUsbMemoryPointer : NCECommand {
    public byte Cab { get; set; }
    public byte Offset { get; set; }

    /// <summary>Sends the command and returns the reply.</summary>
    public ICmdResult Send(IAdapter adapter) => Execute(adapter);

    protected override ICmdResult Execute(IAdapter adapter) {
        adapter.SendData([0xB3, Cab, Offset], this);
        return CmdResult.Ok(adapter.RecvData(this) ?? []);
    }
}
