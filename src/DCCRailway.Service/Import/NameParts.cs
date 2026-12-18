using System.Text.RegularExpressions;

namespace DCCRailway.Service.Import;

/// <summary>
/// Splits a name from a source file, such as "Chelsea Yard: (132) Track 3 West", into an area ("Chelsea Yard") and a name
/// ("Track 3 West"). The text before ": " is an area only if it holds a letter and is not a short code such as "B01"; the
/// item's own address in brackets, at the start or end of the name, is dropped.
/// </summary>
public static partial class NameParts {
    public static (string? Area, string? Name) Split(string? raw, int? address) {
        var text = raw?.Trim() ?? "";
        if (text.Length == 0) return (null, null);

        string? area = null;
        var name = text;
        if (AreaPrefix().Match(text) is { Success: true } m) {
            var candidate = m.Groups["area"].Value.Trim();
            if (candidate.Any(char.IsLetter) && !Code().IsMatch(candidate)) {
                area = candidate;
                name = m.Groups["rest"].Value.Trim();
            }
        }

        if (address is { } a) {
            var own = $"({a})";
            if (name.StartsWith(own, StringComparison.Ordinal)) name = name[own.Length..].TrimStart();
            if (name.EndsWith(own, StringComparison.Ordinal)) name = name[..^own.Length].TrimEnd();
        }
        return (area, name.Length == 0 ? null : name);
    }

    [GeneratedRegex(@"^(?<area>[^:]+?)\s*:\s+(?<rest>.+)$")]
    private static partial Regex AreaPrefix();

    [GeneratedRegex(@"^[A-Za-z]{1,3}\d+$")]
    private static partial Regex Code();
}
