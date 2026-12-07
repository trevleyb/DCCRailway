using DCCRailway.Controller.Actions;
using DCCRailway.Controller.Adapters.Base;
using DCCRailway.Controller.Adapters.Events;

namespace DCCRailway.Service.Test.Fakes;

/// <summary>
/// In-memory <see cref="IAdapter"/> for byte-level tests. Records every send in <see cref="Sent"/>;
/// the next <see cref="RecvData"/> returns <see cref="Reply"/> applied to the last bytes sent.
/// </summary>
public sealed class FakeAdapter : IAdapter {
    private byte[]? _pending;

    public List<byte[]> Sent { get; } = [];
    public Func<byte[], byte[]?> Reply { get; set; } = _ => [(byte)'!'];
    /// <summary>When true, SendData throws <see cref="IOException"/> (simulates an unplugged port).</summary>
    public bool ThrowOnSend { get; set; }

    public bool IsConnected { get; private set; } = true;
    public void Connect() => IsConnected = true;
    public void Disconnect() => IsConnected = false;
    public void Dispose() { }

    public void SendData(string data, ICommand? command) => SendData(System.Text.Encoding.ASCII.GetBytes(data), command);

    public void SendData(byte[] data, ICommand? command) {
        if (ThrowOnSend) throw new IOException("Fake adapter: port unplugged.");
        var copy = (byte[])data.Clone();
        Sent.Add(copy);
        _pending = Reply(copy);
    }

    public byte[]? RecvData(ICommand? command = null) {
        var reply = _pending;
        _pending = null;
        return reply;
    }

#pragma warning disable CS0067
    public event EventHandler<DataRecvArgs>? DataReceived;
    public event EventHandler<DataSentArgs>? DataSent;
    public event EventHandler<DataErrorArgs>? ErrorOccurred;
#pragma warning restore CS0067
}
