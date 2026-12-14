namespace DCCRailway.Service.Config;

/// <summary>
/// One checker error and the item it is about, so a form or a batch edit can show it against the right row.
/// <paramref name="Kind"/> is the kind's name as it appears in <c>/api/{kind}</c> (<c>turnouts</c>, <c>signal-systems</c>), or
/// <c>railway</c> for the settings; <paramref name="Id"/> is the item's id. Either may be null: a duplicate id names no kind, a
/// settings message names no id, and a message about no single item has neither.
/// </summary>
public sealed record ConfigMessage(string Text, string? Kind, string? Id) {
    /// <summary>The kind name of the settings (<c>railway.json</c>).</summary>
    public const string RailwayKind = "railway";

    /// <summary>A message about no item.</summary>
    public static ConfigMessage Plain(string text) => new(text, null, null);

    /// <summary>One message about no item for each of <paramref name="texts"/>.</summary>
    public static IReadOnlyList<ConfigMessage> Plain(IEnumerable<string> texts) => [.. texts.Select(Plain)];

    /// <summary>The texts of <paramref name="items"/>, in order: the <c>errors</c> list that lines up with them.</summary>
    public static IReadOnlyList<string> Texts(IEnumerable<ConfigMessage> items) => [.. items.Select(m => m.Text)];
}
