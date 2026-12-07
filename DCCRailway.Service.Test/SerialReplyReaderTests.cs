using DCCRailway.Controller.Adapters;
using Microsoft.Extensions.Time.Testing;

namespace DCCRailway.Service.Test;

[TestFixture]
public class SerialReplyReaderTests {
    /// <summary>Fake port: each byte becomes readable at its offset (ms) after construction, on a fake clock that sleeping advances.</summary>
    private sealed class FakePort {
        private readonly (int AtMs, byte Value)[] _bytes;
        private readonly DateTimeOffset _start;
        private int _consumed;
        public FakeTimeProvider Time { get; } = new();

        public FakePort(params (int AtMs, byte Value)[] bytes) {
            _bytes = bytes;
            _start = Time.GetUtcNow();
        }

        private int Available() {
            var elapsed = (Time.GetUtcNow() - _start).TotalMilliseconds;
            return _bytes.Skip(_consumed).TakeWhile(b => b.AtMs <= elapsed).Count();
        }

        public SerialReplyReader Reader(int gapMs = 20) => new(Available, Read, Time, d => Time.Advance(d), gapMs);

        private int Read(byte[] buffer, int offset, int count) {
            var n = Math.Min(count, Available());
            for (var i = 0; i < n; i++) buffer[offset + i] = _bytes[_consumed++].Value;
            return n;
        }
    }

    [Test]
    public void ReturnsBytesAbove0x7FUnchanged() {
        var port = new FakePort((0, 0x3F), (0, 0xFF));
        Assert.That(port.Reader().Read(500), Is.EqualTo(new byte[] { 0x3F, 0xFF }));
    }

    [Test]
    public void WaitsForFirstByte() {
        var port = new FakePort((100, 0x21));
        Assert.That(port.Reader().Read(500), Is.EqualTo(new byte[] { 0x21 }));
    }

    [Test]
    public void NoReply_ThrowsTimeout() {
        var port = new FakePort();
        var ex = Assert.Throws<TimeoutException>(() => port.Reader().Read(50));
        Assert.That(ex!.Message, Does.Contain("No reply from the command station"));
    }

    [Test]
    public void ReadsSplitReply() {
        var port = new FakePort((10, 0x3F), (15, 0xFF));
        Assert.That(port.Reader(gapMs: 20).Read(500), Is.EqualTo(new byte[] { 0x3F, 0xFF }));
    }

    [Test]
    public void ReturnsAfterInterByteGap_LeavingLaterBytes() {
        var port = new FakePort((0, 0x01), (100, 0x02));
        Assert.That(port.Reader(gapMs: 20).Read(500), Is.EqualTo(new byte[] { 0x01 }));
    }
}
