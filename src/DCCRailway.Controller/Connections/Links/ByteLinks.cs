using System.IO.Ports;
using System.Net.Sockets;
using DCCRailway.Controller.Connections.Config;

namespace DCCRailway.Controller.Connections.Links;

/// <summary>
/// Opens the byte stream to a command station a <see cref="LinkSettings"/> describes: its serial port, or a TCP connection
/// to its address. Each call of the returned function opens a fresh one; the stream owns the port or socket.
/// </summary>
public static class ByteLinks {
    /// <param name="handshake">the serial flow control the station's interface needs (a Digitrax PR3 wants RTS/CTS).</param>
    public static Func<CancellationToken, Task<Stream>> For(LinkSettings settings, Handshake handshake = Handshake.None) {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.Problems() is [var problem, ..]) throw new ArgumentException($"{settings.Station}: {problem}.", nameof(settings));
        if (settings.IsNetwork) {
            var host = settings.Host!.Trim();
            var port = settings.NetworkPort;
            var wait = settings.AnswerTime * 3;
            return ct => OpenTcpAsync(host, port, wait, ct);
        }
        var name = settings.Port!.Trim();
        var baud = settings.Baud;
        return ct => Task.Run(() => OpenSerial(name, baud, handshake), ct);
    }

    private static Stream OpenSerial(string name, int baud, Handshake handshake) {
        var port = new SerialPort(name, baud, Parity.None, 8, StopBits.One) {
            Handshake = handshake, ReadTimeout = SerialPort.InfiniteTimeout, WriteTimeout = 2000, DtrEnable = true,
            RtsEnable = handshake == Handshake.None
        };
        try {
            port.Open();
            port.DiscardInBuffer();
            return new Owned(port.BaseStream, port);
        } catch {
            port.Dispose();
            throw;
        }
    }

    private static async Task<Stream> OpenTcpAsync(string host, int port, TimeSpan wait, CancellationToken ct) {
        var client = new TcpClient { NoDelay = true };
        try {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(wait);
            try {
                await client.ConnectAsync(host, port, timeout.Token).ConfigureAwait(false);
            } catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
                throw new TimeoutException($"nothing answered at {host}:{port}");
            }
            return new Owned(client.GetStream(), client);
        } catch {
            client.Dispose();
            throw;
        }
    }

    /// <summary>A stream that also disposes what it came from (the serial port or TCP client).</summary>
    private sealed class Owned(Stream inner, IDisposable owner) : Stream {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken ct) => inner.FlushAsync(ct);
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => inner.ReadAsync(buffer, ct);
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) => inner.WriteAsync(buffer, ct);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing) {
            if (disposing) {
                try { inner.Dispose(); } catch (IOException) { } catch (ObjectDisposedException) { }
                owner.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
