using System.Globalization;
using DCCRailway.Controller.Connections.Links;

namespace DCCRailway.Controller.Lenz;

/// <summary>
/// One XpressNet message: a header byte (its low four bits the number of data bytes), the data, and an XOR of all of them.
/// </summary>
public sealed record XpressNetMessage(byte[] Bytes) {
    public byte Header => Bytes[0];

    public byte this[int i] => Bytes[i];

    public int Length => Bytes.Length;

    public override string ToString() => string.Join(' ', Bytes.Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));

    /// <summary>A message of this header and data, the header's length and the XOR filled in.</summary>
    public static XpressNetMessage Of(byte command, params byte[] data) {
        var bytes = new byte[data.Length + 2];
        bytes[0] = (byte)((command & 0xF0) | data.Length);
        data.CopyTo(bytes, 1);
        bytes[^1] = Xor(bytes.AsSpan(0, bytes.Length - 1));
        return new XpressNetMessage(bytes);
    }

    public static byte Xor(ReadOnlySpan<byte> bytes) {
        byte x = 0;
        foreach (var b in bytes) x ^= b;
        return x;
    }
}

/// <summary>XpressNet's commands (from Lenz's XpressNet specification, version 3.6).</summary>
public static class XpressNet {
    public static XpressNetMessage Power(bool on) => XpressNetMessage.Of(0x20, on ? (byte)0x81 : (byte)0x80);

    public static XpressNetMessage StopAll => XpressNetMessage.Of(0x80);

    public static XpressNetMessage StatusRequest => XpressNetMessage.Of(0x20, 0x24);

    public static XpressNetMessage VersionRequest => XpressNetMessage.Of(0x20, 0x21);

    /// <summary>A loco's two address bytes: up to 99 short, more (or a long address) long.</summary>
    public static (byte High, byte Low) Address(int loco, bool isLong) =>
        isLong || loco > 99 ? ((byte)(0xC0 | ((loco >> 8) & 0x3F)), (byte)(loco & 0xFF)) : ((byte)0, (byte)loco);

    /// <summary>Speed 0 to 126 at 128 steps: 0 stop, 1 emergency stop, 2 to 127; the top bit forward.</summary>
    public static XpressNetMessage Speed(int loco, bool isLong, int speed, bool forward, bool emergency = false) {
        var (h, l) = Address(loco, isLong);
        var step = emergency ? 1 : speed == 0 ? 0 : speed + 1;
        return XpressNetMessage.Of(0xE0, 0x13, h, l, (byte)((forward ? 0x80 : 0) | step));
    }

    public static XpressNetMessage Stop(int loco, bool isLong) {
        var (h, l) = Address(loco, isLong);
        return XpressNetMessage.Of(0x90, h, l);
    }

    /// <summary>The message setting the group of functions <paramref name="function"/> is in, from all the loco's function bits.</summary>
    public static XpressNetMessage Functions(int loco, bool isLong, int function, uint on) {
        var (h, l) = Address(loco, isLong);
        bool F(int f) => (on & (1u << f)) != 0;
        byte Bits(int first, int count) {
            var b = 0;
            for (var i = 0; i < count; i++) if (F(first + i)) b |= 1 << i;
            return (byte)b;
        }
        return function switch {
            <= 4 => XpressNetMessage.Of(0xE0, 0x20, h, l, (byte)((F(0) ? 0x10 : 0) | Bits(1, 4))),
            <= 8 => XpressNetMessage.Of(0xE0, 0x21, h, l, Bits(5, 4)),
            <= 12 => XpressNetMessage.Of(0xE0, 0x22, h, l, Bits(9, 4)),
            <= 20 => XpressNetMessage.Of(0xE0, 0x23, h, l, Bits(13, 8)),
            _ => XpressNetMessage.Of(0xE0, 0x28, h, l, Bits(21, 8))
        };
    }

    /// <summary>An accessory 1 to 1024: output 1 (closed, straight) or 2 (thrown), switched on or off.</summary>
    public static XpressNetMessage Accessory(int address, bool thrown, bool on) {
        var a = address - 1;
        return XpressNetMessage.Of(0x50, (byte)(a >> 2), (byte)(0x80 | (on ? 0x08 : 0) | ((a & 0x03) << 1) | (thrown ? 1 : 0)));
    }

    /// <summary>The feedback-module inputs a feedback broadcast reports: sensor number (from 1, eight per module) and state.</summary>
    public static IEnumerable<(int Number, bool Active)> Inputs(XpressNetMessage m) {
        for (var i = 1; i + 1 < m.Length - 1; i += 2) {
            var module = m[i];
            var data = m[i + 1];
            if (((data >> 5) & 0x03) != 0x02) continue; // a turnout's feedback, not a feedback module
            var upper = (data & 0x10) != 0;
            for (var bit = 0; bit < 4; bit++) yield return (module * 8 + (upper ? 4 : 0) + bit + 1, (data & (1 << bit)) != 0);
        }
    }
}

/// <summary>
/// XpressNet bytes into messages: with the LI-USB header each message has 0xFF 0xFE before it; without, a message whose XOR
/// is wrong is dropped a byte at a time until one fits.
/// </summary>
public sealed class XpressNetFramer(bool header) : IFramer<XpressNetMessage> {
    private readonly List<byte> _part = [];
    private bool _seenFf;
    private bool _open = !header;

    public static byte[] Encode(XpressNetMessage m, bool header) => header ? [0xFF, 0xFE, .. m.Bytes] : m.Bytes;

    public IEnumerable<XpressNetMessage> Push(ReadOnlySpan<byte> bytes) {
        var found = new List<XpressNetMessage>();
        foreach (var b in bytes) {
            if (header && _part.Count == 0 && !_open) {
                if (b == 0xFF) _seenFf = true;
                else if (b == 0xFE && _seenFf) { _open = true; _seenFf = false; }
                else _seenFf = false;
                continue;
            }
            _part.Add(b);
            while (_part.Count > 0) {
                var length = (_part[0] & 0x0F) + 2;
                if (_part.Count < length) break;
                var message = _part.Take(length).ToArray();
                if (XpressNetMessage.Xor(message.AsSpan(0, length - 1)) == message[^1]) {
                    found.Add(new XpressNetMessage(message));
                    _part.RemoveRange(0, length);
                    if (header) { _open = false; _part.Clear(); }
                } else if (header) {
                    _part.Clear();
                    _open = false;
                } else {
                    _part.RemoveAt(0);
                }
            }
        }
        return found;
    }

    public void Reset() {
        _part.Clear();
        _seenFf = false;
        _open = !header;
    }
}
