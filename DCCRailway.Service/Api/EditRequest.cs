using System.Text.Json;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Api;

/// <summary>
/// One edit as the API takes it, in a batch (<c>POST /api/config/edits</c>). <paramref name="Op"/> is <c>add</c> (needs
/// <paramref name="Item"/>), <c>update</c> (<paramref name="Id"/> and <paramref name="Item"/>), <c>remove</c>
/// (<paramref name="Id"/>) or <c>rename</c> (<paramref name="Id"/> and <paramref name="NewId"/>). <paramref name="Kind"/> is a
/// path name (see <see cref="ApiJson.KindPath"/>).
/// </summary>
public sealed record EditRequest(string Op, string Kind, string? Id, JsonElement? Item, string? NewId) {
    /// <exception cref="FormatException">an unknown op or kind, or a field the op needs is missing.</exception>
    public ConfigEdit ToEdit() {
        if (!ApiJson.TryKind(Kind ?? "", out var kind)) throw new FormatException($"unknown kind '{Kind}'");
        return Op switch {
            "add"    => new ConfigEdit.Add(kind, RequiredItem()),
            "update" => new ConfigEdit.Update(kind, RequiredId(), RequiredItem()),
            "remove" => new ConfigEdit.Remove(kind, RequiredId()),
            "rename" => new ConfigEdit.Rename(kind, RequiredId(), string.IsNullOrEmpty(NewId) ? throw new FormatException("rename needs a newId") : NewId),
            _        => throw new FormatException($"unknown op '{Op}': use add, update, remove or rename")
        };
    }

    private string RequiredId() => string.IsNullOrEmpty(Id) ? throw new FormatException($"{Op} needs an id") : Id;

    private JsonElement RequiredItem() =>
        Item is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } item ? item : throw new FormatException($"{Op} needs an item");
}
