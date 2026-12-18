using System.Text.Json;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Api;

/// <summary>
/// One edit as the API takes it, in a batch (<c>POST /api/config/edits</c>). <paramref name="Op"/> is <c>add</c> (needs
/// <paramref name="Item"/>), <c>update</c> (<paramref name="Id"/> and <paramref name="Item"/>), <c>remove</c>
/// (<paramref name="Id"/>) or <c>rename</c> (<paramref name="Id"/> and <paramref name="NewId"/>), each with a
/// <paramref name="Kind"/> (a path name, see <see cref="ApiJson.KindPath"/>); or, with no kind, <c>setRuleBook</c> (the book's
/// name in <paramref name="Id"/> and its <paramref name="Text"/>), <c>removeRuleBook</c> (<paramref name="Id"/>) or
/// <c>setSettings</c> (the settings in <paramref name="Item"/>) or <c>setDisplay</c> (the display settings in <paramref name="Item"/>). The batch reply carries the checker's warnings for every op.
/// </summary>
public sealed record EditRequest(string Op, string? Kind, string? Id, JsonElement? Item, string? NewId, string? Text = null) {
    /// <exception cref="FormatException">an unknown op or kind, or a field the op needs is missing.</exception>
    public ConfigEdit ToEdit() {
        switch (Op) {
            case "setRuleBook":    return new ConfigEdit.SetRuleBook(RequiredId(), Text ?? throw new FormatException("setRuleBook needs a text"));
            case "removeRuleBook": return new ConfigEdit.SetRuleBook(RequiredId(), null);
            case "setSettings":    return new ConfigEdit.SetSettings(RequiredItem());
            case "setDisplay":     return new ConfigEdit.SetDisplay(RequiredItem());
        }
        if (!ApiJson.TryKind(Kind ?? "", out var kind)) throw new FormatException($"unknown kind '{Kind}'");
        return Op switch {
            "add"    => new ConfigEdit.Add(kind, RequiredItem()),
            "update" => new ConfigEdit.Update(kind, RequiredId(), RequiredItem()),
            "remove" => new ConfigEdit.Remove(kind, RequiredId()),
            "rename" => new ConfigEdit.Rename(kind, RequiredId(), string.IsNullOrEmpty(NewId) ? throw new FormatException("rename needs a newId") : NewId),
            _        => throw new FormatException($"unknown op '{Op}': use add, update, remove, rename, setRuleBook, removeRuleBook, setSettings or setDisplay")
        };
    }

    private string RequiredId() => string.IsNullOrEmpty(Id) ? throw new FormatException($"{Op} needs an id") : Id;

    private JsonElement RequiredItem() =>
        Item is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } item ? item : throw new FormatException($"{Op} needs an item");
}
