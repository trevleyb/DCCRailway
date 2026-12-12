namespace DCCRailway.Controller.Adapters;

/// <summary>
///     Waits for a command station reply on a byte stream and returns it exactly as received.
///     Waits up to the timeout for the first byte (throws <see cref="TimeoutException" /> if none),
///     then keeps reading while more bytes arrive within <c>interByteGapMs</c>.
///     Abstracted over delegates, a <see cref="TimeProvider" /> and a sleep action so it can be tested without hardware or real time.
/// </summary>
public sealed class SerialReplyReader {
    public const int DefaultInterByteGapMs = 20;
    public const int DefaultPollIntervalMs = 1;

    private readonly Func<int>                  _bytesAvailable;
    private readonly Func<byte[], int, int, int> _read;
    private readonly TimeProvider               _time;
    private readonly Action<TimeSpan>           _sleep;
    private readonly int                        _interByteGapMs;
    private readonly int                        _pollIntervalMs;

    /// <param name="bytesAvailable">Number of bytes that can be read now without blocking</param>
    /// <param name="read">Reads into (buffer, offset, count), returning the number of bytes read</param>
    /// <param name="time">Clock used for timeouts (defaults to the system clock)</param>
    /// <param name="sleep">Pause between polls (defaults to <see cref="Thread.Sleep(TimeSpan)" />)</param>
    public SerialReplyReader(Func<int> bytesAvailable, Func<byte[], int, int, int> read, TimeProvider? time = null,
                             Action<TimeSpan>? sleep = null, int interByteGapMs = DefaultInterByteGapMs, int pollIntervalMs = DefaultPollIntervalMs) {
        _bytesAvailable = bytesAvailable;
        _read           = read;
        _time           = time ?? TimeProvider.System;
        _sleep          = sleep ?? Thread.Sleep;
        _interByteGapMs = interByteGapMs;
        _pollIntervalMs = pollIntervalMs;
    }

    /// <exception cref="TimeoutException">No byte arrived within <paramref name="timeoutMs" /></exception>
    public byte[] Read(int timeoutMs) {
        var result = new List<byte>();
        var buffer = new byte[256];
        var start  = _time.GetTimestamp();

        while (true) {
            var available = _bytesAvailable();
            if (available > 0) {
                var n = _read(buffer, 0, Math.Min(available, buffer.Length));
                if (n > 0) {
                    for (var i = 0; i < n; i++) result.Add(buffer[i]);
                    start = _time.GetTimestamp(); // restart the clock: the gap is measured from the last byte
                    continue;
                }
            }

            var limit = result.Count == 0 ? timeoutMs : _interByteGapMs;
            if (_time.GetElapsedTime(start).TotalMilliseconds >= limit) {
                if (result.Count == 0) throw new TimeoutException($"No reply from the command station within {timeoutMs} ms");
                return result.ToArray();
            }
            _sleep(TimeSpan.FromMilliseconds(_pollIntervalMs));
        }
    }
}
