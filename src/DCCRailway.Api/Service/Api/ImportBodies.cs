using System.Text.Json;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Api;

/// <summary>Whether an imported item is new to the layout or replaces one with the same id.</summary>
public enum ImportChange { New, Changed }

/// <summary>
/// One item an import would add (<see cref="ImportChange.New"/>) or replace (<see cref="ImportChange.Changed"/>):
/// <paramref name="Item"/> is the whole item as <c>POST /api/config/edits</c> takes it. <paramref name="Name"/>,
/// <paramref name="Area"/> and <paramref name="Address"/> (an address as text, or a sensor's aiu "cab:pin"; null when the item
/// has none) are for a table of what will be created.
/// </summary>
public sealed record ImportItem(ConfigKind Kind, string Id, string? Name, string? Area, string? Address, ImportChange Change, JsonElement Item) {
    /// <summary>The edit that applies it: <c>add</c> for a new item, <c>update</c> for a changed one.</summary>
    public EditRequest Edit() => Change == ImportChange.New
        ? new EditRequest("add", ApiJson.KindPath(Kind), null, Item, null)
        : new EditRequest("update", ApiJson.KindPath(Kind), Id, Item, null);
}

/// <summary>An entry of the file that an import could not map, and why.</summary>
public sealed record ImportSkipped(ConfigKind Kind, string Id, string? Name, string Reason);

/// <summary>Something an import noticed about some of its items, such as turnouts that look like signal lamps.</summary>
public sealed record ImportNotice(string Text, ConfigKind Kind, IReadOnlyList<string> Ids);

/// <summary>
/// The reply of <c>POST /api/import/{format}</c>: what the file would add or change (<paramref name="Items"/>), how many of its
/// items already match the layout (<paramref name="Unchanged"/>), what could not be mapped (<paramref name="Skipped"/>) and what
/// was noticed (<paramref name="Notices"/>). Nothing is applied until the chosen items' edits are posted to <c>/api/config/edits</c>.
/// </summary>
public sealed record ImportProposal(string Format, IReadOnlyList<ImportItem> Items, int Unchanged, IReadOnlyList<ImportSkipped> Skipped,
    IReadOnlyList<ImportNotice> Notices);
