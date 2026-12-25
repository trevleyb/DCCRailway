using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DCCRailway.Controller.Connections.Links;

namespace DCCRailway.Controller.Esu;

/// <summary>
/// One block from an ECoS: a reply (<c>&lt;REPLY get(1, status)&gt;</c>, its head the command it answers) or an event
/// (<c>&lt;EVENT 1&gt;</c>, its head the object), its lines, and the <c>&lt;END 0 (OK)&gt;</c> that closes it.
/// </summary>
public sealed partial record EcosMessage(bool IsEvent, string Head, IReadOnlyList<string> Lines, int Code, string Text) {
    public bool Ok => Code == 0;

    /// <summary>The value of <paramref name="option"/> in the lines about object <paramref name="id"/> ("1 status[GO]" → "GO").</summary>
    public string? Value(int id, string option) {
        foreach (var line in Lines) {
            var m = Option().Match(line);
            if (m.Success && m.Groups["id"].Value == id.ToString(CultureInfo.InvariantCulture)
                && string.Equals(m.Groups["option"].Value, option, StringComparison.OrdinalIgnoreCase)) return m.Groups["value"].Value.Trim().Trim('"');
        }
        return null;
    }

    /// <summary>Each line's object id and the value of <paramref name="option"/> in it ("1000 addr[3]").</summary>
    public IEnumerable<(int Id, string Value)> Values(string option) {
        foreach (var line in Lines) {
            var m = Option().Match(line);
            if (m.Success && string.Equals(m.Groups["option"].Value, option, StringComparison.OrdinalIgnoreCase))
                yield return (int.Parse(m.Groups["id"].Value, CultureInfo.InvariantCulture), m.Groups["value"].Value.Trim().Trim('"'));
        }
    }

    [GeneratedRegex(@"^(?<id>\d+)\s+(?<option>\w+)\[(?<value>[^\]]*)\]")]
    private static partial Regex Option();
}

/// <summary>An ECoS's lines into its blocks; a line outside a block is skipped.</summary>
public sealed partial class EcosFramer : IFramer<EcosMessage> {
    private readonly StringBuilder _line = new();
    private readonly List<string> _lines = [];
    private (bool IsEvent, string Head)? _open;

    public IEnumerable<EcosMessage> Push(ReadOnlySpan<byte> bytes) {
        var found = new List<EcosMessage>();
        foreach (var b in bytes) {
            if (b == (byte)'\n') {
                if (Line(_line.ToString().TrimEnd('\r')) is { } m) found.Add(m);
                _line.Clear();
            } else if (_line.Length < 4096) {
                _line.Append((char)b);
            }
        }
        return found;
    }

    private EcosMessage? Line(string line) {
        if (Start().Match(line) is { Success: true } start) {
            _open = (start.Groups["kind"].Value == "EVENT", start.Groups["head"].Value.Trim());
            _lines.Clear();
            return null;
        }
        if (_open is not { } open) return null;
        if (End().Match(line) is { Success: true } end) {
            _open = null;
            return new EcosMessage(open.IsEvent, open.Head, [.. _lines], int.Parse(end.Groups["code"].Value, CultureInfo.InvariantCulture), end.Groups["text"].Value);
        }
        if (_lines.Count < 10_000) _lines.Add(line.Trim());
        return null;
    }

    public void Reset() {
        _line.Clear();
        _lines.Clear();
        _open = null;
    }

    [GeneratedRegex(@"^<(?<kind>REPLY|EVENT)\s+(?<head>.*)>$")]
    private static partial Regex Start();

    [GeneratedRegex(@"^<END\s+(?<code>\d+)\s*\(?(?<text>[^)>]*)\)?>$")]
    private static partial Regex End();
}
