using System.Globalization;

namespace DCCRailway.Service.Config;

/// <summary>
/// A turntable's stopping positions: <see cref="TurntableConfig.Steps"/> evenly round the circle, step 1 at the top (0°) and
/// the rest clockwise. With both ends of the bridge lining up, the far end of a step is half way round.
/// </summary>
public static class TurntableSteps {
    public const int MinSteps = 2, MaxSteps = 72, DefaultSteps = 24;

    /// <summary>The angle of <paramref name="step"/>, in degrees from the top, clockwise.</summary>
    public static double Angle(int step, int steps) => steps < 1 ? 0 : (step - 1) * 360.0 / steps;

    /// <summary>The step the bridge's far end is at when its near end is at <paramref name="step"/>; null when only one end lines up.</summary>
    public static int? FarEnd(int step, int steps, bool bothEnds) =>
        bothEnds && steps >= 2 ? ((step - 1 + steps / 2) % steps) + 1 : null;

    /// <summary>
    /// The steps in <paramref name="text"/>: parts split by commas, each a step or a range (<c>a–b</c> or <c>a-b</c>, spaces
    /// anywhere, either way round). Empty parts are skipped; a part that is not a step of 1 to <paramref name="steps"/> is left
    /// out and named in <paramref name="problems"/>. Sorted, each once.
    /// </summary>
    public static IReadOnlyList<int> Parse(string? text, int steps, out IReadOnlyList<string> problems) {
        var found = new SortedSet<int>();
        var wrong = new List<string>();
        foreach (var raw in (text ?? "").Split(',')) {
            var part = raw.Trim();
            if (part.Length == 0) continue;
            var ends = part.Replace('–', '-').Replace('—', '-').Split('-', StringSplitOptions.TrimEntries);
            if (ends.Length is < 1 or > 2 || ends.Any(e => !int.TryParse(e, NumberStyles.None, CultureInfo.InvariantCulture, out _))) {
                wrong.Add($"'{part}' is not a step or a range");
                continue;
            }
            var a = int.Parse(ends[0], CultureInfo.InvariantCulture);
            var b = ends.Length == 2 ? int.Parse(ends[1], CultureInfo.InvariantCulture) : a;
            if (a > b) (a, b) = (b, a);
            if (a < 1) { wrong.Add($"'{part}' is not a step: steps start at 1"); continue; }
            if (b > steps) { wrong.Add($"'{part}' is beyond {steps} steps"); continue; }
            for (var s = a; s <= b; s++) found.Add(s);
        }
        problems = wrong;
        return [.. found];
    }

    /// <summary><paramref name="steps"/> as the page writes them: runs of three or more as <c>a–b</c>, the rest one by one, joined by ", ".</summary>
    public static string Format(IEnumerable<int> steps) {
        var sorted = steps.Distinct().Order().ToList();
        var parts = new List<string>();
        for (var i = 0; i < sorted.Count;) {
            var j = i;
            while (j + 1 < sorted.Count && sorted[j + 1] == sorted[j] + 1) j++;
            if (j - i >= 2) parts.Add($"{sorted[i]}–{sorted[j]}");
            else for (var k = i; k <= j; k++) parts.Add(sorted[k].ToString(CultureInfo.InvariantCulture));
            i = j + 1;
        }
        return string.Join(", ", parts);
    }
}
