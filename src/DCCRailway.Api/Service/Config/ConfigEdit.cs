using System.Text.Json;

namespace DCCRailway.Service.Config;

/// <summary>An edit that can't be applied: a malformed item, a duplicate id, or a missing id or book.</summary>
public sealed class ConfigEditException(string message, EditFailure failure = EditFailure.Rejected, string? kind = null, string? id = null) : Exception(message) {
    /// <summary>The kind (as in <c>/api/{kind}</c>, or <c>railway</c>) of the item the edit is about; null when it names none.</summary>
    public string? Kind { get; } = kind;

    /// <summary>The id of the item the edit is about; null when it names none.</summary>
    public string? Id { get; } = id;

    /// <summary>The refusal text and the item it is about.</summary>
    public ConfigMessage ToMessage() => new(Message, Kind, Id);

    /// <summary>Why the edit can't be applied (<see cref="EditFailure.Malformed"/>, <see cref="EditFailure.NotFound"/> or <see cref="EditFailure.Rejected"/>).</summary>
    public EditFailure Failure { get; } = failure;
}

/// <summary>One edit to a config. A batch of them is applied, in order, by <c>ConfigEdits.Apply</c>.</summary>
public abstract record ConfigEdit {
    private ConfigEdit() { }

    /// <summary>Adds <paramref name="Item"/> (the JSON of one list entry) to the list of <paramref name="Kind"/>.</summary>
    public sealed record Add(ConfigKind Kind, JsonElement Item) : ConfigEdit;

    /// <summary>Replaces the entry <paramref name="Id"/> with <paramref name="Item"/>, which must keep the id (use <see cref="Rename"/>).</summary>
    public sealed record Update(ConfigKind Kind, string Id, JsonElement Item) : ConfigEdit;

    /// <summary>Removes the entry <paramref name="Id"/>. References to it are left for the checker to report.</summary>
    public sealed record Remove(ConfigKind Kind, string Id) : ConfigEdit;

    /// <summary>Renames the entry and rewrites every reference to it (<c>ReferenceMap</c>).</summary>
    public sealed record Rename(ConfigKind Kind, string OldId, string NewId) : ConfigEdit;

    /// <summary>
    /// Sets the rule book <paramref name="Name"/> to <paramref name="Text"/>, which must declare <c>book "Name"</c>; null removes it.
    /// A new book is the file <c>rules/Name.rules</c>. The text is kept in <see cref="RailwayConfig.RuleBookTexts"/>.
    /// </summary>
    public sealed record SetRuleBook(string Name, string? Text) : ConfigEdit;

    /// <summary>
    /// Replaces the settings of <c>railway.json</c> (<c>name</c>, <c>defaultThrottleConnection</c>, <c>routeStepMs</c>, <c>port</c>)
    /// with <paramref name="Item"/>; a field left out takes its default, as if the file were edited by hand. A new port takes effect
    /// when the server next starts.
    /// </summary>
    public sealed record SetSettings(JsonElement Item) : ConfigEdit;

    /// <summary>
    /// Replaces the display settings (<c>display</c> in <c>railway.json</c>) with <paramref name="Item"/>; a field left out takes its
    /// default. The other settings are kept.
    /// </summary>
    public sealed record SetDisplay(JsonElement Item) : ConfigEdit;
}

/// <summary>A rename made by a batch, for the reconciler to move running state from the old id to the new one.</summary>
public sealed record RenameRecord(ConfigKind Kind, string OldId, string NewId);
