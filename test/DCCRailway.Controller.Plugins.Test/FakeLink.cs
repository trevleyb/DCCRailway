using System.Text;
using System.Threading.Channels;

namespace DCCRailway.Controller.Plugins.Test;

/// <summary>
/// A command station at the other end of a link: what the connection writes is kept (<see cref="Written"/>) and handed to
/// <see cref="Answer"/>, which may say something back; <see cref="Say(byte[])"/> sends the connection bytes as the station
/// would; <see cref="Hangup"/> ends the link.
/// </summary>
public sealed class FakeLink : Stream {
    private readonly Channel<byte[]> _incoming = Channel.CreateUnbounded<byte[]>();
    private readonly List<byte> _written = [];
    private readonly Lock _gate = new();
    private byte[] _left = [];

    /// <summary>Called with each write; may <see cref="Say(byte[])"/> an answer.</summary>
    public Action<FakeLink, byte[]>? Answer { get; set; }

    public byte[] Written { get { lock (_gate) return [.. _written]; } }

    public string WrittenText => Encoding.ASCII.GetString(Written);

    public bool Disposed { get; private set; }

    public void Say(byte[] bytes) => _incoming.Writer.TryWrite(bytes);

    public void Say(string text) => Say(Encoding.ASCII.GetBytes(text));

    public void Hangup() => _incoming.Writer.TryComplete();

    public void ClearWritten() { lock (_gate) _written.Clear(); }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) {
        if (_left.Length == 0) {
            if (!await _incoming.Reader.WaitToReadAsync(ct).ConfigureAwait(false)) return 0;
            if (!_incoming.Reader.TryRead(out var next)) return 0;
            _left = next;
        }
        var n = Math.Min(buffer.Length, _left.Length);
        _left.AsMemory(0, n).CopyTo(buffer);
        _left = _left[n..];
        return n;
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) {
        ObjectDisposedException.ThrowIf(Disposed, this);
        var bytes = buffer.ToArray();
        lock (_gate) _written.AddRange(bytes);
        Answer?.Invoke(this, bytes);
        return ValueTask.CompletedTask;
    }

    public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
    public override void Write(byte[] buffer, int offset, int count) => WriteAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
    public override void Flush() { }
    public override Task FlushAsync(CancellationToken ct) => Task.CompletedTask;
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing) {
        Disposed = true;
        Hangup();
        base.Dispose(disposing);
    }

    /// <summary>Waits until <paramref name="done"/> holds, failing after 5 s.</summary>
    public static async Task UntilAsync(Func<bool> done, string what) {
        for (var i = 0; i < 500; i++) {
            if (done()) return;
            await Task.Delay(10);
        }
        Assert.Fail($"never: {what}");
    }
}
