using DCCRailway.Client;
using DCCRailway.Service.Api;
using DCCRailway.Web.State;

namespace DCCRailway.Web.Components;

/// <summary>What the item chips share: how an item is named, and reading the railway when there may be nothing to read yet.</summary>
internal static class Chips {
    public const string NotKnown = "not known";

    /// <summary>The words for states: the shell's (cascaded by StyleWordsScope), else Cobalt's with each sensor's own.</summary>
    public static DCCRailway.Web.State.StateWords Words(DCCRailway.Web.State.StateWords? cascaded, RailwayState state) =>
        cascaded ?? DCCRailway.Web.State.StateWords.Of(DCCRailway.Service.Config.Styles.Default, Snapshot(state)?.Config.Sensors);

    /// <summary>A word as a chip says it: lower case.</summary>
    public static string Say(string word) => DCCRailway.Web.State.StateWords.Lower(word);

    /// <summary>The id, then the configured name when there is one: what a chip shows as what it is.</summary>
    public static string Label(string id, string? name) => string.IsNullOrWhiteSpace(name) ? id : $"{id} {name.Trim()}";

    /// <summary>The railway's state now; null when there is none yet (the client's mirror before its first snapshot).</summary>
    public static RailwaySnapshot? Snapshot(RailwayState state) {
        try {
            return state.Snapshot;
        } catch (InvalidOperationException ex) when (ex.Message == StateMirror.UnavailableText) {
            return null;
        }
    }
}
