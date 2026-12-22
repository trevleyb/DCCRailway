using System.Numerics;
using DCCRailway.Controller.Connections.Programming;
using DCCRailway.Service.Api;

namespace DCCRailway.Service.Decoders;

/// <summary>A <see cref="DecoderSetting"/>'s value read from CV values, and the CV values that write one. Loads in the browser.</summary>
public static class DecoderValues {
    public const int LongAddressBase = 192;

    /// <summary>The bits a mask of 8 <c>X</c>/<c>V</c> characters picks (first character bit 7); null for any other mask.</summary>
    public static byte? Bits(string mask) {
        if (mask is not { Length: 8 }) return null;
        var bits = 0;
        for (var i = 0; i < 8; i++) {
            bits <<= 1;
            switch (mask[i]) {
                case 'V': bits |= 1; break;
                case 'X': break;
                default:  return null;
            }
        }
        return (byte)bits;
    }

    /// <summary>Whether a mask picks at least one bit and its bits are together (<c>XXVVVXXX</c>, not <c>VXVXXXXX</c>).</summary>
    public static bool Usable(string mask) {
        if (Bits(mask) is not { } bits || bits == 0) return false;
        var shifted = bits >> BitOperations.TrailingZeroCount(bits);
        return (shifted & (shifted + 1)) == 0;
    }

    /// <summary>How many bits a mask picks.</summary>
    public static int Width(string mask) => BitOperations.PopCount(Bits(mask) ?? 0);

    /// <summary>The setting's value from <paramref name="cvs"/>; null when a CV it needs is not there.</summary>
    public static int? Read(DecoderSetting setting, IReadOnlyDictionary<int, byte> cvs) {
        ArgumentNullException.ThrowIfNull(setting);
        ArgumentNullException.ThrowIfNull(cvs);
        if (setting.Cvs.Any(cv => !cvs.ContainsKey(cv))) return null;
        return setting.Kind switch {
            DecoderSetting.LongAddress => (cvs[setting.Cvs[0]] & 0x3F) * 256 + cvs[setting.Cvs[1]],
            DecoderSetting.Split => ((Field(cvs[setting.Cvs[1]], setting.HighMask ?? "VVVVVVVV") << Width(setting.Mask)) | Field(cvs[setting.Cvs[0]], setting.Mask))
                                    * setting.Factor + setting.Offset,
            _ => Field(cvs[setting.Cvs[0]], setting.Mask)
        };
    }

    /// <summary>The CV values that make the setting <paramref name="value"/>, each CV once, the other bits kept from <paramref name="current"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// value outside Min..Max, or not one of the choices' values; a split value between its factor's steps; more than the
    /// setting's bits hold (a definition's range wider than its mask: written, it would be cut off to another value).
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// a read-only setting ("{Label} is read-only": writing CV 8 resets many decoders); a partly masked CV not in
    /// <paramref name="current"/>: "read CV {n} first".
    /// </exception>
    public static IReadOnlyList<CvValue> Write(DecoderSetting setting, int value, IReadOnlyDictionary<int, byte> current) {
        ArgumentNullException.ThrowIfNull(setting);
        ArgumentNullException.ThrowIfNull(current);
        if (setting.ReadOnly) throw new InvalidOperationException($"{setting.Label} is read-only");
        if (value < setting.Min || value > setting.Max) {
            throw new ArgumentOutOfRangeException(nameof(value), value, $"{setting.Label} is {setting.Min} to {setting.Max}, got {value}");
        }
        if (setting.Choices.Count > 0 && setting.Choices.All(c => c.Value != value)) {
            throw new ArgumentOutOfRangeException(nameof(value), value, $"{value} is not one of the choices for {setting.Label}");
        }
        var stored = value;
        if (setting.Kind == DecoderSetting.Split) {
            if ((value - setting.Offset) % setting.Factor != 0) {
                throw new ArgumentOutOfRangeException(nameof(value), value, $"{setting.Label} goes in steps of {setting.Factor} from {setting.Offset}, got {value}");
            }
            stored = (value - setting.Offset) / setting.Factor;
        }
        var bits = setting.Kind switch {
            DecoderSetting.LongAddress => 14,
            DecoderSetting.Split => Width(setting.Mask) + Width(setting.HighMask ?? "VVVVVVVV"),
            _ => Width(setting.Mask)
        };
        if (stored < 0 || stored > (1 << bits) - 1) {
            var top = setting.Kind == DecoderSetting.Split ? ((1 << bits) - 1) * setting.Factor + setting.Offset : (1 << bits) - 1;
            throw new ArgumentOutOfRangeException(nameof(value), value, $"{setting.Label} is {setting.Min} to {Math.Min(setting.Max, top)}, got {value}");
        }
        return setting.Kind switch {
            DecoderSetting.LongAddress => [new CvValue(setting.Cvs[0], (byte)(LongAddressBase + (value >> 8))), new CvValue(setting.Cvs[1], (byte)(value & 0xFF))],
            DecoderSetting.Split => [
                Put(setting.Cvs[0], setting.Mask, stored & ((1 << Width(setting.Mask)) - 1), current),
                Put(setting.Cvs[1], setting.HighMask ?? "VVVVVVVV", stored >> Width(setting.Mask), current)
            ],
            _ => [Put(setting.Cvs[0], setting.Mask, value, current)]
        };
    }

    private static int Field(byte cv, string mask) {
        var bits = Bits(mask) ?? 0xFF;
        return (cv & bits) >> BitOperations.TrailingZeroCount(bits | 0x100);
    }

    private static CvValue Put(int cv, string mask, int field, IReadOnlyDictionary<int, byte> current) {
        var bits = Bits(mask) ?? 0xFF;
        var placed = (field << BitOperations.TrailingZeroCount(bits | 0x100)) & bits;
        if (bits == 0xFF) return new CvValue(cv, (byte)placed);
        if (!current.TryGetValue(cv, out var old)) throw new InvalidOperationException($"read CV {cv} first");
        return new CvValue(cv, (byte)((old & ~bits) | placed));
    }
}
