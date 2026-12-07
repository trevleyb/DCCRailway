using System;

namespace DCCRailway.Controller.NCE.Connections;

/// <summary>Decodes the 2-byte NCE AIU status reply (0x9B) into per-pin occupancy.</summary>
public static class AiuDecoder {
    /// <summary>
    ///     Returns 14 entries, index 0 = pin 1. Reply bytes are active-low: byte 0 holds pins 9..14 in bits 0..5
    ///     (top two bits unused), byte 1 holds pins 1..8 in bits 0..7. A cleared bit means occupied.
    /// </summary>
    public static bool[] Decode(byte[] reply) {
        if (reply == null || reply.Length < 2) throw new ArgumentException("AIU reply must be at least 2 bytes.", nameof(reply));
        var result = new bool[14];
        for (var pin = 1; pin <= 14; pin++) {
            var bit = pin <= 8 ? pin - 1 : pin - 9;
            var b = pin <= 8 ? reply[1] : reply[0];
            result[pin - 1] = (b & (1 << bit)) == 0;
        }
        return result;
    }
}
