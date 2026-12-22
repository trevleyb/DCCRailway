using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using DCCPacketAnalyser.Analyser;
using DCCPacketAnalyser.Analyser.Base;
using DCCPacketAnalyser.Analyser.Messages;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Events;

namespace DCCRailway.Controller.NCE.Connections;

/// <summary>
/// What the packet analyser's lines say: each line (hex bytes with the check byte, e.g. <c>03 3F 90 AC</c>) decoded with
/// Trevor's DCCPacketAnalyser library, as <see cref="LocoHeard"/> and <see cref="AccessoryHeard"/>, raised only when what was
/// heard for that loco's speed, that loco's function group or that accessory output differs from the last time.
/// </summary>
/// <remarks>
/// The library is used for what kind of packet a line is and its loco address. Three things come from the bytes instead,
/// because the library's answer is not what is needed here:
/// <list type="bullet">
/// <item>Each line gets a new <see cref="PacketAnalyser"/>: the library calls a packet a duplicate when its summary matches an
/// earlier one, and outputs 1 to 4 of one accessory decoder share a summary (<c>A0001R</c>).</item>
/// <item>An accessory's output and its activate bit: the library's address is the decoder's board number. Only activate packets
/// count (the "off" half of a pair is ignored).</item>
/// <item>Function bits: the library's <c>BitValues</c> does not hold F0 where the packet does.</item>
/// </list>
/// A 28-step speed is scaled to 126 steps. A stop or an emergency stop is speed 0 in the last direction heard.
/// </remarks>
public sealed class PacketHearing(string connection) {
    public const int MaxAccessory = 2044;

    /// <summary>The longest part-line kept while waiting for its end; a DCC packet's line is far shorter.</summary>
    public const int MaxLine = 256;

    /// <summary>How many characters wait for a line end.</summary>
    public int Waiting => _partial.Length;

    private readonly Dictionary<Key, object> _last = new();
    private readonly Dictionary<(int, DCCAddressType), DCCDirection> _direction = new();
    private readonly StringBuilder _partial = new();

    private readonly record struct Key(string Kind, int Address, DCCAddressType Type, int Group);

    /// <summary>Text as it came from the port: whole lines (ending in CR, LF or both) are heard; the rest waits for the next read.</summary>
    public IReadOnlyList<RailwayEvent> Take(string text) {
        ArgumentNullException.ThrowIfNull(text);
        _partial.Append(text);
        var all = _partial.ToString();
        var end = all.LastIndexOfAny(['\r', '\n']);
        if (end < 0) {
            // No line end yet: keep only the tail, so a port sending something other than lines cannot fill memory.
            if (_partial.Length > MaxLine) _partial.Remove(0, _partial.Length - MaxLine);
            return [];
        }
        _partial.Clear().Append(all, end + 1, all.Length - end - 1);
        return all[..end].Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).SelectMany(Hear).ToList();
    }

    /// <summary>One line: what it says that is new, or nothing (a repeat, idle, a packet not heard here, or not a packet).</summary>
    public IReadOnlyList<RailwayEvent> Hear(string line) {
        ArgumentNullException.ThrowIfNull(line);
        if (string.IsNullOrWhiteSpace(line)) return [];
        IPacketMessage message;
        try {
            message = new PacketAnalyser().Decode(line.Trim());
        } catch (Exception ex) when (ex is ArgumentException or FormatException or IndexOutOfRangeException or OverflowException) {
            return [];
        }
        var heard = message switch {
            AccessoryMessage                            => Accessory(Bytes(line)),
            SpeedAndDirectionMessage s when IsLoco(s)  => Speed(s, Bytes(line)),
            FunctionsMessage f when IsLoco(f)          => Functions(f, Bytes(line)),
            _                                          => null
        };
        return heard is null ? [] : [heard];
    }

    /// <summary>Forgets what was heard (the connection was lost): the next packet of each kind is heard again.</summary>
    public void Reset() {
        _last.Clear();
        _direction.Clear();
        _partial.Clear();
    }

    private static bool IsLoco(IPacketMessage m) => m.AddressType is AddressTypeEnum.Short or AddressTypeEnum.Long;

    private static DCCAddressType Type(IPacketMessage m) => m.AddressType == AddressTypeEnum.Long ? DCCAddressType.Long : DCCAddressType.Short;

    /// <summary>The line's bytes (spaces or none between them); empty when it is not whole hex bytes.</summary>
    private static byte[] Bytes(string line) {
        var hex = string.Concat(line.Where(c => !char.IsWhiteSpace(c)));
        if (hex.Length % 2 != 0) return [];
        var bytes = new byte[hex.Length / 2];
        for (var i = 0; i < bytes.Length; i++) {
            if (!byte.TryParse(hex.AsSpan(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out bytes[i])) return [];
        }
        return bytes;
    }

    private RailwayEvent? Accessory(byte[] b) {
        if (b.Length < 3) return null;
        if ((b[1] & 0x08) == 0) return null; // not an activate packet
        var board = (((~b[1] >> 4) & 7) << 6) | (b[0] & 0x3F);
        var output = (board - 1) * 4 + ((b[1] >> 1) & 3) + 1;
        if (output is < 1 or > MaxAccessory) return null;
        var state = (b[1] & 1) == 1 ? DCCTurnoutState.Closed : DCCTurnoutState.Thrown;
        return Changed(new Key("accessory", output, DCCAddressType.Accessory, 0), state)
            ? new AccessoryHeard(connection, output, state)
            : null;
    }

    private RailwayEvent? Speed(SpeedAndDirectionMessage s, byte[] b) {
        var type = Type(s);
        var at = type == DCCAddressType.Long ? 2 : 1; // the instruction byte, after the address
        var steps128 = b.Length > at && b[at] == 0x3F;
        var last = _direction.GetValueOrDefault((s.Address, type), DCCDirection.Forward);
        int speed;
        DCCDirection direction;
        switch (s.Direction) {
            case DirectionEnum.Forward or DirectionEnum.Reverse:
                direction = s.Direction == DirectionEnum.Forward ? DCCDirection.Forward : DCCDirection.Reverse;
                speed = steps128 ? s.Speed : (int)Math.Round(s.Speed * 126.0 / 28, MidpointRounding.AwayFromZero);
                break;
            case DirectionEnum.Stop or DirectionEnum.EStop:
                // A stop's packet still carries its direction bit: keep it when it is there.
                direction = b.Length > at + (steps128 ? 1 : 0) ? DirectionBit(b, at, steps128) ?? last : last;
                speed = 0;
                break;
            default:
                return null;
        }
        _direction[(s.Address, type)] = direction;
        return Changed(new Key("speed", s.Address, type, 0), (speed, direction))
            ? new LocoHeard(connection, new DCCAddress(s.Address, type), Math.Clamp(speed, 0, 126), direction, new Dictionary<int, bool>())
            : null;
    }

    private static DCCDirection? DirectionBit(byte[] b, int at, bool steps128) {
        if (steps128) return (b[at + 1] & 0x80) != 0 ? DCCDirection.Forward : DCCDirection.Reverse;
        return (b[at] & 0xC0) == 0x40 ? ((b[at] & 0x20) != 0 ? DCCDirection.Forward : DCCDirection.Reverse) : null;
    }

    private RailwayEvent? Functions(FunctionsMessage f, byte[] b) {
        var type = Type(f);
        var at = type == DCCAddressType.Long ? 2 : 1;
        if (b.Length <= at) return null;
        var functions = new Dictionary<int, bool>();
        void Bits(int first, int count, int value) {
            for (var i = 0; i < count; i++) functions[first + i] = (value & (1 << i)) != 0;
        }
        switch (f.Group) {
            case FunctionsGroupEnum.F0F4:
                functions[0] = (b[at] & 0x10) != 0;
                Bits(1, 4, b[at]);
                break;
            case FunctionsGroupEnum.F5F8: Bits(5, 4, b[at]); break;
            case FunctionsGroupEnum.F9F12: Bits(9, 4, b[at]); break;
            case FunctionsGroupEnum.F13F20 when b.Length > at + 1: Bits(13, 8, b[at + 1]); break;
            case FunctionsGroupEnum.F21F28 when b.Length > at + 1: Bits(21, 8, b[at + 1]); break;
            default: return null;
        }
        var value = string.Concat(functions.OrderBy(kv => kv.Key).Select(kv => kv.Value ? '1' : '0'));
        return Changed(new Key("functions", f.Address, type, (int)f.Group), value)
            ? new LocoHeard(connection, new DCCAddress(f.Address, type), null, null, functions)
            : null;
    }

    private bool Changed(Key key, object value) {
        if (_last.TryGetValue(key, out var was) && was.Equals(value)) return false;
        _last[key] = value;
        return true;
    }
}
