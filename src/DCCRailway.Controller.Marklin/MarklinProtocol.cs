using System.Buffers.Binary;
using System.Globalization;
using DCCRailway.Controller.Connections.Links;

namespace DCCRailway.Controller.Marklin;

/// <summary>
/// One Märklin CAN frame as the Central Station sends it over TCP: a 29-bit id (priority, command, response bit, hash) in four
/// bytes, the data length, and eight data bytes.
/// </summary>
public sealed record MarklinFrame(byte Command, bool Response, ushort Hash, byte[] Data) {
    public const int Size = 13;

    public byte this[int i] => Data[i];

    /// <summary>The first four data bytes, a UID, as one number.</summary>
    public uint Uid => Data.Length >= 4 ? BinaryPrimitives.ReadUInt32BigEndian(Data) : 0;

    public byte[] Bytes {
        get {
            var bytes = new byte[Size];
            BinaryPrimitives.WriteUInt32BigEndian(bytes, ((uint)Command << 17) | (Response ? 1u << 16 : 0) | Hash);
            bytes[4] = (byte)Data.Length;
            Data.CopyTo(bytes, 5);
            return bytes;
        }
    }

    public static MarklinFrame Parse(ReadOnlySpan<byte> bytes) {
        var id = BinaryPrimitives.ReadUInt32BigEndian(bytes);
        var length = Math.Min((int)bytes[4], 8);
        return new MarklinFrame((byte)((id >> 17) & 0xFF), (id & 0x10000) != 0, (ushort)(id & 0xFFFF), bytes.Slice(5, length).ToArray());
    }

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Command:X2}{(Response ? "r" : "")} {string.Join(' ', Data.Select(b => b.ToString("X2", CultureInfo.InvariantCulture)))}");
}

/// <summary>The Central Station's commands (from Märklin's CS2 CAN protocol, version 2.0).</summary>
public static class CanCommands {
    public const byte System = 0x00, LocoSpeed = 0x04, LocoDirection = 0x05, LocoFunction = 0x06, Accessory = 0x0B, S88Event = 0x11, Ping = 0x18;
    public const byte Stop = 0x00, Go = 0x01, LocoEmergencyStop = 0x03;

    /// <summary>This program's own UID on the CAN bus ("DCCR"), from which its frames' hash comes.</summary>
    public const uint OurUid = 0x44434352;

    /// <summary>The hash of a UID: its two halves XORed, then shaped so it can never be mistaken for a CS1 frame.</summary>
    public static ushort HashOf(uint uid) {
        var h = (ushort)((uid >> 16) ^ (uid & 0xFFFF));
        return (ushort)(((h << 3) & 0xFF00) | 0x0300 | (h & 0x7F));
    }

    public static readonly ushort OurHash = HashOf(OurUid);

    private static MarklinFrame Frame(byte command, uint uid, params byte[] more) {
        var data = new byte[4 + more.Length];
        BinaryPrimitives.WriteUInt32BigEndian(data, uid);
        more.CopyTo(data, 4);
        return new MarklinFrame(command, false, OurHash, data);
    }

    public static uint DccLoco(int address) => 0xC000u + (uint)address;

    public static uint Turnout(int address, bool motorola) => (motorola ? 0x3000u : 0x3800u) + (uint)(address - 1);

    public static MarklinFrame Power(bool on) => Frame(System, 0, on ? Go : Stop);

    public static MarklinFrame EmergencyStop(uint loco) => Frame(System, loco, LocoEmergencyStop);

    /// <summary>Speed 0 to 126 as the Central Station's 0 to 1000.</summary>
    public static MarklinFrame Speed(uint loco, int speed) {
        var value = (ushort)Math.Round(speed * 1000.0 / 126, MidpointRounding.AwayFromZero);
        return Frame(LocoSpeed, loco, (byte)(value >> 8), (byte)value);
    }

    public static MarklinFrame Direction(uint loco, bool forward) => Frame(LocoDirection, loco, forward ? (byte)1 : (byte)2);

    public static MarklinFrame Function(uint loco, int function, bool on) => Frame(LocoFunction, loco, (byte)function, on ? (byte)1 : (byte)0);

    /// <summary>A turnout or light: position 1 green (straight, on), 0 red (round, off); its current on or off.</summary>
    public static MarklinFrame Switch(uint accessory, bool green, bool current) => Frame(Accessory, accessory, green ? (byte)1 : (byte)0, current ? (byte)1 : (byte)0);

    public static MarklinFrame PingAll => new(Ping, false, OurHash, []);

    /// <summary>An S88 event's sensor number: the contact on the Central Station's own bus, or a Link S88's device × 1000 + contact.</summary>
    public static int SensorOf(MarklinFrame m) {
        var device = BinaryPrimitives.ReadUInt16BigEndian(m.Data);
        var contact = BinaryPrimitives.ReadUInt16BigEndian(m.Data.AsSpan(2));
        return device == 0 ? contact : device * 1000 + contact;
    }
}

/// <summary>The Central Station's TCP stream into 13-byte frames.</summary>
public sealed class MarklinFramer : IFramer<MarklinFrame> {
    private readonly byte[] _part = new byte[MarklinFrame.Size];
    private int _count;

    public IEnumerable<MarklinFrame> Push(ReadOnlySpan<byte> bytes) {
        var found = new List<MarklinFrame>();
        foreach (var b in bytes) {
            _part[_count++] = b;
            if (_count < MarklinFrame.Size) continue;
            _count = 0;
            found.Add(MarklinFrame.Parse(_part));
        }
        return found;
    }

    public void Reset() => _count = 0;
}
