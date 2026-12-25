using System.Globalization;
using System.Text;
using DCCRailway.Controller.Connections.Links;

namespace DCCRailway.Controller.DccEx;

/// <summary>
/// One DCC-EX message, a <c>&lt;…&gt;</c> with its opcode (the first character, case matters) and the words after it:
/// <c>&lt;p1&gt;</c> is opcode 'p', words ["1"]; <c>&lt;iDCC-EX V-5.4.0 / MEGA / STANDARD_MOTOR_SHIELD / 7&gt;</c> is 'i' and the
/// rest as one text.
/// </summary>
public sealed record DccExMessage(char Opcode, string Text) {
    public IReadOnlyList<string> Words { get; } = Text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Word <paramref name="i"/> as a number, or null.</summary>
    public int? Number(int i) => i < Words.Count && int.TryParse(Words[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

    public override string ToString() => $"<{Opcode}{Text}>";
}

/// <summary>
/// DCC-EX's native protocol: commands and replies are text in angle brackets; anything outside them (the station's
/// diagnostics, a WiFi banner) is skipped.
/// </summary>
public sealed class DccExFramer : IFramer<DccExMessage> {
    private const int Most = 1024;
    private readonly StringBuilder _part = new();
    private bool _inside;

    public IEnumerable<DccExMessage> Push(ReadOnlySpan<byte> bytes) {
        var found = new List<DccExMessage>();
        foreach (var b in bytes) {
            var c = (char)b;
            if (c == '<') {
                _inside = true;
                _part.Clear();
            } else if (c == '>' && _inside) {
                _inside = false;
                if (_part.Length > 0) found.Add(new DccExMessage(_part[0], _part.ToString(1, _part.Length - 1).Trim()));
                _part.Clear();
            } else if (_inside) {
                if (_part.Length >= Most) { _inside = false; _part.Clear(); } // never closed: drop it
                else if (c is not ('\r' or '\n')) _part.Append(c);
            }
        }
        return found;
    }

    public void Reset() {
        _inside = false;
        _part.Clear();
    }
}

/// <summary>DCC-EX's commands, as the bytes to send.</summary>
public static class DccExCommands {
    public static byte[] Of(string command) => Encoding.ASCII.GetBytes($"<{command}>");

    public static byte[] Power(bool on) => Of(on ? "1" : "0");

    public static byte[] Status => Of("s");

    /// <summary>Speed 0 to 126 (−1 an emergency stop), forward or not.</summary>
    public static byte[] Throttle(int cab, int speed, bool forward) => Of(FormattableString.Invariant($"t {cab} {speed} {(forward ? 1 : 0)}"));

    public static byte[] Function(int cab, int function, bool on) => Of(FormattableString.Invariant($"F {cab} {function} {(on ? 1 : 0)}"));

    /// <summary>An accessory by its linear address (1 to 2044): on (thrown) or off (closed).</summary>
    public static byte[] Accessory(int address, bool on) => Of(FormattableString.Invariant($"a {address} {(on ? 1 : 0)}"));

    /// <summary>An extended accessory (a signal decoder) and its aspect.</summary>
    public static byte[] Aspect(int address, int aspect) => Of(FormattableString.Invariant($"A {address} {aspect}"));

    public static byte[] Sensors => Of("Q");

    public static byte[] ReadCv(int cv) => Of(FormattableString.Invariant($"R {cv}"));

    public static byte[] WriteCv(int cv, int value) => Of(FormattableString.Invariant($"W {cv} {value}"));

    public static byte[] WriteCvOnMain(int cab, int cv, int value) => Of(FormattableString.Invariant($"w {cab} {cv} {value}"));
}
