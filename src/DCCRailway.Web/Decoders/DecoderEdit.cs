using System.Globalization;
using DCCRailway.Controller.Connections.Programming;
using DCCRailway.Service.Api;
using DCCRailway.Service.Decoders;

namespace DCCRailway.Web.Decoders;

/// <summary>One line of the diff: a setting (null for a CV no setting of this file covers), what it was, what it will be.</summary>
public sealed record DecoderChange(DecoderSetting? Setting, string Label, string From, string To);

/// <summary>
/// What is known of a decoder (CV values read or written this visit) and a working copy over it, which the user's edits and a
/// restore change. Editing a setting goes through <see cref="DecoderValues.Write"/> on the working copy, so two settings
/// sharing a CV become one write. Nothing here talks to the server.
/// </summary>
public sealed class DecoderEdit {
    public const string NotRead = "not read";

    private readonly Dictionary<int, byte> _known;
    private readonly Dictionary<int, byte> _working;

    /// <param name="keep">a previous edit whose known and working values carry over (another decoder was chosen).</param>
    public DecoderEdit(DecoderDefinition definition, DecoderEdit? keep = null) {
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        _known = keep is null ? [] : new Dictionary<int, byte>(keep._known);
        _working = keep is null ? [] : new Dictionary<int, byte>(keep._working);
        Cvs = definition.Settings.SelectMany(s => s.Cvs).Distinct().Order().ToList();
    }

    public DecoderDefinition Definition { get; }

    /// <summary>The CV values read, or written, this visit.</summary>
    public IReadOnlyDictionary<int, byte> Known => _known;

    /// <summary>Every CV the settings use, each once, ascending.</summary>
    public IReadOnlyList<int> Cvs { get; }

    /// <summary>The setting's value in the working copy; null when a CV it needs is not known.</summary>
    public int? Value(DecoderSetting setting) => DecoderValues.Read(setting, _working);

    /// <summary>The value in words: a choice's label, else the number; <see cref="NotRead"/> when not known.</summary>
    public string Text(DecoderSetting setting) => Words(setting, Value(setting));

    public bool IsChanged(DecoderSetting setting) => Value(setting) != DecoderValues.Read(setting, _known);

    /// <summary>Puts <paramref name="value"/> in the working copy; null when taken, else why not (nothing is changed then).</summary>
    public string? Set(DecoderSetting setting, int value) {
        IReadOnlyList<CvValue> writes;
        try {
            writes = DecoderValues.Write(setting, value, _working);
        } catch (ArgumentOutOfRangeException ex) {
            return ex.Message;
        } catch (InvalidOperationException ex) {
            return ex.Message;
        }
        foreach (var w in writes) _working[w.Cv] = w.Value;
        return null;
    }

    /// <summary>Values read or written: now known, and a working value equal to one stops being a change.</summary>
    public void Learn(IEnumerable<CvValue> values) {
        foreach (var v in values) {
            // A value learned over a pending one replaces it only when they agree; a read never throws an edit away.
            var pending = _working.TryGetValue(v.Cv, out var w) && (!_known.TryGetValue(v.Cv, out var k) || k != w);
            _known[v.Cv] = v.Value;
            if (!pending) _working[v.Cv] = v.Value;
        }
    }

    /// <summary>A restore: each value into the working copy (written only when the user writes).</summary>
    public void Take(IEnumerable<CvValue> values) {
        var readOnly = Definition.Settings.Where(s => s.ReadOnly).SelectMany(s => s.Cvs)
                                 .Except(Definition.Settings.Where(s => !s.ReadOnly).SelectMany(s => s.Cvs)).ToHashSet();
        foreach (var v in values) {
            if (v.Cv is VersionCv or ManufacturerCv || readOnly.Contains(v.Cv)) continue;
            _working[v.Cv] = v.Value;
        }
    }

    /// <summary>The decoder's version and manufacturer: never written back (on many decoders a write to CV 8 resets them).</summary>
    public const int VersionCv = 7, ManufacturerCv = 8;

    /// <summary>The working copy back to what is known.</summary>
    public void Forget() {
        _working.Clear();
        foreach (var (cv, value) in _known) _working[cv] = value;
    }

    /// <summary>The working values that are not known, or differ from what is: what Write sends, ascending CV.</summary>
    public IReadOnlyList<CvValue> Writes =>
        _working.Where(w => !_known.TryGetValue(w.Key, out var k) || k != w.Value).OrderBy(w => w.Key).Select(w => new CvValue(w.Key, w.Value)).ToList();

    /// <summary>Each setting whose value differs, in the file's order, then each CV to write that no setting covers.</summary>
    public IReadOnlyList<DecoderChange> Changes {
        get {
            var changes = Definition.Settings.Where(IsChanged)
                                    .Select(s => new DecoderChange(s, s.Label, Words(s, DecoderValues.Read(s, _known)), Text(s))).ToList();
            var covered = Cvs.ToHashSet();
            changes.AddRange(Writes.Where(w => !covered.Contains(w.Cv)).Select(w => new DecoderChange(null, $"CV {w.Cv}",
                _known.TryGetValue(w.Cv, out var k) ? Num(k) : NotRead, Num(w.Value))));
            return changes;
        }
    }

    /// <summary>The CVs in words: <c>CV 3</c>, <c>CV 29 bit 5</c>, <c>CV 29 bits 0–1</c>, <c>CV 17 and 18</c>.</summary>
    public static string Where(DecoderSetting setting) {
        ArgumentNullException.ThrowIfNull(setting);
        if (setting.Cvs.Count > 1) return $"CV {setting.Cvs[0]} and {setting.Cvs[1]}";
        var bits = DecoderValues.Bits(setting.Mask) ?? 0xFF;
        if (bits == 0xFF) return $"CV {setting.Cvs[0]}";
        var low = System.Numerics.BitOperations.TrailingZeroCount(bits);
        var high = 7 - System.Numerics.BitOperations.LeadingZeroCount((uint)bits << 24);
        return low == high ? $"CV {setting.Cvs[0]} bit {low}" : $"CV {setting.Cvs[0]} bits {low}–{high}";
    }

    private static string Words(DecoderSetting setting, int? value) =>
        value is not { } v ? NotRead
        : setting.Choices.FirstOrDefault(c => c.Value == v) is { } choice ? choice.Label
        : setting.Choices.Count > 0 ? $"{Num(v)} (not one of this file's choices)"
        : Num(v);

    private static string Num(int value) => value.ToString(CultureInfo.InvariantCulture);
}
