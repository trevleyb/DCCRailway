using System.Globalization;
using System.Text;
using DCCRailway.Controller.Connections.Links;

namespace DCCRailway.Controller.Digitrax;

/// <summary>One LocoNet message: its opcode first, its checksum last (every byte XORed together gives 0xFF).</summary>
public sealed record LocoNetMessage(byte[] Bytes) {
    public byte Opcode => Bytes[0];

    public byte this[int i] => Bytes[i];

    public int Length => Bytes.Length;

    public override string ToString() => string.Join(' ', Bytes.Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));

    /// <summary>A message of these bytes with its checksum added.</summary>
    public static LocoNetMessage Of(params byte[] body) {
        var bytes = new byte[body.Length + 1];
        body.CopyTo(bytes, 0);
        bytes[^1] = Checksum(body);
        return new LocoNetMessage(bytes);
    }

    public static byte Checksum(ReadOnlySpan<byte> body) {
        byte x = 0xFF;
        foreach (var b in body) x ^= b;
        return x;
    }

    /// <summary>A message's length from its opcode: bits 6 and 5 give 2, 4 or 6 bytes, or the length in the next byte.</summary>
    public static int? LengthOf(byte opcode, byte? next) => ((opcode >> 5) & 0x03) switch {
        0 => 2, 1 => 4, 2 => 6, _ => next
    };
}

/// <summary>LocoNet's opcodes and bits (from Digitrax's LocoNet Personal Use Edition).</summary>
public static class LocoNet {
    public const byte Idle = 0x85, PowerOn = 0x83, PowerOff = 0x82, Busy = 0x81;
    public const byte LocoSpeed = 0xA0, LocoDirF = 0xA1, LocoSound = 0xA2;
    public const byte SwitchRequest = 0xB0, SwitchReport = 0xB1, InputReport = 0xB2, LongAck = 0xB4, SlotStat1 = 0xB5;
    public const byte MoveSlots = 0xBA, RequestSlot = 0xBB, LocoAddress = 0xBF;
    public const byte SlotRead = 0xE7, ImmediatePacket = 0xED, SlotWrite = 0xEF;

    public const byte DirForward = 0x20, DirF0 = 0x10;
    public const byte SwitchClosed = 0x20, SwitchOn = 0x10;
    public const byte InputSwitch = 0x20, InputHigh = 0x10;
    public const byte StatusMask = 0x30, InUse = 0x30, Common = 0x10;
    public const byte ModeMask = 0x07, Mode128 = 0x03;
    public const byte TrackPower = 0x01;

    public static LocoNetMessage Power(bool on) => LocoNetMessage.Of(on ? PowerOn : PowerOff);

    public static LocoNetMessage Address(int loco) => LocoNetMessage.Of(LocoAddress, (byte)((loco >> 7) & 0x7F), (byte)(loco & 0x7F));

    public static LocoNetMessage NullMove(int slot) => LocoNetMessage.Of(MoveSlots, (byte)slot, (byte)slot);

    public static LocoNetMessage Status1(int slot, byte stat1) => LocoNetMessage.Of(SlotStat1, (byte)slot, (byte)(stat1 & 0x7F));

    public static LocoNetMessage ReadSlot(int slot) => LocoNetMessage.Of(RequestSlot, (byte)slot, 0);

    /// <summary>Speed 0 to 126, as LocoNet's 0 (stop), 1 (emergency stop) and 2 to 127.</summary>
    public static LocoNetMessage Speed(int slot, int speed, bool emergency = false) =>
        LocoNetMessage.Of(LocoSpeed, (byte)slot, (byte)(emergency ? 1 : speed == 0 ? 0 : speed + 1));

    public static LocoNetMessage DirF(int slot, byte dirf) => LocoNetMessage.Of(LocoDirF, (byte)slot, (byte)(dirf & 0x3F));

    public static LocoNetMessage Sound(int slot, byte snd) => LocoNetMessage.Of(LocoSound, (byte)slot, (byte)(snd & 0x0F));

    /// <summary>A switch (accessory) 1 to 2048: closed or thrown, its output on or off.</summary>
    public static LocoNetMessage Switch(int address, bool closed, bool on) {
        var a = address - 1;
        return LocoNetMessage.Of(SwitchRequest, (byte)(a & 0x7F), (byte)(((a >> 7) & 0x0F) | (closed ? SwitchClosed : 0) | (on ? SwitchOn : 0)));
    }

    /// <summary>A raw DCC packet (without its error byte) for the command station to send, repeated up to 7 more times.</summary>
    public static LocoNetMessage Packet(byte[] packet, int repeats = 3) {
        if (packet.Length is < 2 or > 5) throw new ArgumentOutOfRangeException(nameof(packet), "a DCC packet here is 2 to 5 bytes");
        var im = new byte[5];
        byte dhi = 0x20;
        for (var i = 0; i < packet.Length; i++) {
            im[i] = (byte)(packet[i] & 0x7F);
            if ((packet[i] & 0x80) != 0) dhi |= (byte)(1 << i);
        }
        return LocoNetMessage.Of(ImmediatePacket, 0x0B, 0x7F, (byte)((packet.Length << 4) | Math.Clamp(repeats, 0, 7)), dhi, im[0], im[1], im[2], im[3], im[4]);
    }

    /// <summary>A loco's address bytes in a DCC packet: one for a short address, two for a long one.</summary>
    public static byte[] DccAddress(int loco, bool isLong) =>
        isLong ? [(byte)(0xC0 | ((loco >> 8) & 0x3F)), (byte)(loco & 0xFF)] : [(byte)(loco & 0x7F)];

    /// <summary>The DCC packet setting functions 9 to 12, 13 to 20 or 21 to 28 (<paramref name="first"/> 9, 13 or 21) of a loco.</summary>
    public static byte[] FunctionPacket(int loco, bool isLong, int first, uint functions) {
        var address = DccAddress(loco, isLong);
        byte[] instruction = first switch {
            9 => [(byte)(0xA0 | ((functions >> 9) & 0x0F))],
            13 => [0xDE, (byte)((functions >> 13) & 0xFF)],
            21 => [0xDF, (byte)((functions >> 21) & 0xFF)],
            _ => throw new ArgumentOutOfRangeException(nameof(first))
        };
        return [.. address, .. instruction];
    }

    /// <summary>The DCC packet for an extended (signal) accessory 1 to 2044 and its aspect 0 to 31.</summary>
    public static byte[] AspectPacket(int address, int aspect) {
        var board = ((address - 1) >> 2) + 1;
        var output = (address - 1) & 0x03;
        return [(byte)(0x80 | (board & 0x3F)), (byte)(0x01 | ((~board >> 2) & 0x70) | (output << 1)), (byte)(aspect & 0x1F)];
    }

    /// <summary>The sensor an input report is about, and whether it is active: LocoNet numbers each input from 1.</summary>
    public static (int Number, bool Active) Input(LocoNetMessage m) {
        var raw = ((m[2] & 0x0F) << 7) | (m[1] & 0x7F);
        return (raw * 2 + ((m[2] & InputSwitch) != 0 ? 2 : 1), (m[2] & InputHigh) != 0);
    }

    /// <summary>A switch request's address, whether closed, and whether its output is on.</summary>
    public static (int Address, bool Closed, bool On) SwitchOf(LocoNetMessage m) =>
        ((((m[2] & 0x0F) << 7) | (m[1] & 0x7F)) + 1, (m[2] & SwitchClosed) != 0, (m[2] & SwitchOn) != 0);

    /// <summary>A slot read's loco address.</summary>
    public static int SlotAddress(LocoNetMessage m) => (m[9] << 7) | m[4];
}

/// <summary>LocoNet over a PR3, PR4 or LocoBuffer: raw messages; a byte with its top bit set starts one, and a bad checksum drops it.</summary>
public sealed class LocoNetFramer : IFramer<LocoNetMessage> {
    private readonly List<byte> _part = [];

    public IEnumerable<LocoNetMessage> Push(ReadOnlySpan<byte> bytes) {
        var found = new List<LocoNetMessage>();
        foreach (var b in bytes) {
            if ((b & 0x80) != 0) _part.Clear();
            else if (_part.Count == 0) continue; // a data byte with no opcode before it
            _part.Add(b);
            var length = LocoNetMessage.LengthOf(_part[0], _part.Count > 1 ? _part[1] : null);
            if (length is null || _part.Count < length) continue;
            if (length < 2) { _part.Clear(); continue; }
            var message = _part.ToArray();
            _part.Clear();
            if (LocoNetMessage.Checksum(message.AsSpan(0, message.Length - 1)) == message[^1]) found.Add(new LocoNetMessage(message));
        }
        return found;
    }

    public void Reset() => _part.Clear();
}

/// <summary>
/// LocoNet through an LbServer (JMRI's LocoNet over TCP): lines of text, "SEND B0 0B 30 74" out and "RECEIVE B0 0B 30 74" in
/// (the messages sent come back that way too); the server's other lines ("SENT OK", "VERSION …") are skipped.
/// </summary>
public sealed class LbServerFramer : IFramer<LocoNetMessage> {
    private readonly StringBuilder _line = new();

    public static byte[] Encode(LocoNetMessage m) => Encoding.ASCII.GetBytes($"SEND {m}\r\n");

    public IEnumerable<LocoNetMessage> Push(ReadOnlySpan<byte> bytes) {
        var found = new List<LocoNetMessage>();
        foreach (var b in bytes) {
            if (b is (byte)'\n' or (byte)'\r') {
                if (Parse(_line.ToString()) is { } m) found.Add(m);
                _line.Clear();
            } else if (_line.Length < 512) {
                _line.Append((char)b);
            }
        }
        return found;
    }

    private static LocoNetMessage? Parse(string line) {
        var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words is not ["RECEIVE", _, ..]) return null;
        var bytes = new byte[words.Length - 1];
        for (var i = 1; i < words.Length; i++) {
            if (!byte.TryParse(words[i], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out bytes[i - 1])) return null;
        }
        return bytes.Length >= 2 && LocoNetMessage.Checksum(bytes.AsSpan(0, bytes.Length - 1)) == bytes[^1] ? new LocoNetMessage(bytes) : null;
    }

    public void Reset() => _line.Clear();
}
