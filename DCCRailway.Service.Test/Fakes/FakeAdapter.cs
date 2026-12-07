using DCCRailway.Controller.Actions;
using DCCRailway.Controller.Adapters.Base;
using DCCRailway.Controller.Adapters.Events;

namespace DCCRailway.Service.Test.Fakes;

/// <summary>
/// In-memory <see cref="IAdapter"/> for byte-level tests. Records every send in <see cref="Sent"/>;
/// the next <see cref="RecvData"/> returns <see cref="Reply"/> applied to the last bytes sent.
/// Counts <see cref="Overlaps"/>: a <see cref="SendData(byte[], ICommand?)"/> that starts while a previous
/// send has not yet been answered by <see cref="RecvData"/> (interleaved bytes on a real port).
/// </summary>
public sealed class FakeAdapter : IAdapter {
    private readonly Lock _sync = new();
    private byte[]? _pending;
    private Func<Exception>? _recvFault;
    private int _awaitingRecv;
    private int _overlaps;
    private int _connects;
    private volatile bool _throwOnSend;

    /// <summary>Every send, in order. Lock on the list (or use <see cref="SentSnapshot"/>) when reading concurrently.</summary>
    public List<byte[]> Sent { get; } = [];
    public byte[][] SentSnapshot {
        get { lock (Sent) return Sent.ToArray(); }
    }

    public Func<byte[], byte[]?> Reply { get; set; } = _ => [(byte)'!'];
    /// <summary>When true, SendData throws <see cref="IOException"/> (simulates an unplugged port).</summary>
    public bool ThrowOnSend {
        get => _throwOnSend;
        set => _throwOnSend = value;
    }
    /// <summary>When set, SendData throws the exception this returns (checked after <see cref="ThrowOnSend"/>).</summary>
    public Func<Exception>? ThrowOnSendFactory { get; set; }
    /// <summary>When set, RecvData throws the exception this returns, for the reply to <see cref="ThrowOnRecvWhen"/> sends (all sends if null).</summary>
    public Func<Exception>? ThrowOnRecvFactory { get; set; }
    public Func<byte[], bool>? ThrowOnRecvWhen { get; set; }
    /// <summary>Blocks inside SendData for this long, to widen the window in which interleaving would show.</summary>
    public TimeSpan SendDelay { get; set; }
    public int Overlaps => Volatile.Read(ref _overlaps);
    public int Connects => Volatile.Read(ref _connects);

    public bool IsConnected { get; private set; } = true;
    public void Connect() {
        Interlocked.Increment(ref _connects);
        IsConnected = true;
    }
    public void Disconnect() => IsConnected = false;
    public void Dispose() { }

    public void SendData(string data, ICommand? command) => SendData(System.Text.Encoding.ASCII.GetBytes(data), command);

    public void SendData(byte[] data, ICommand? command) {
        if (ThrowOnSend) throw new IOException("Fake adapter: port unplugged.");
        if (ThrowOnSendFactory is { } factory) throw factory();
        if (Interlocked.Exchange(ref _awaitingRecv, 1) == 1) Interlocked.Increment(ref _overlaps);
        var copy = (byte[])data.Clone();
        lock (Sent) Sent.Add(copy);
        if (SendDelay > TimeSpan.Zero) Thread.Sleep(SendDelay);
        var reply = Reply(copy);
        lock (_sync) {
            _pending = reply;
            _recvFault = ThrowOnRecvFactory is not null && (ThrowOnRecvWhen?.Invoke(copy) ?? true) ? ThrowOnRecvFactory : null;
        }
    }

    public byte[]? RecvData(ICommand? command = null) {
        byte[]? reply;
        Func<Exception>? fault;
        lock (_sync) {
            reply = _pending;
            fault = _recvFault;
            _pending = null;
            _recvFault = null;
        }
        Volatile.Write(ref _awaitingRecv, 0);
        if (fault is not null) throw fault();
        return reply;
    }

#pragma warning disable CS0067
    public event EventHandler<DataRecvArgs>? DataReceived;
    public event EventHandler<DataSentArgs>? DataSent;
    public event EventHandler<DataErrorArgs>? ErrorOccurred;
#pragma warning restore CS0067
}
