namespace DCCRailway.Web.State;

/// <summary>Why a watcher of an item or a kind was called.</summary>
public enum Wake {
    /// <summary>An event addressed to the item (or to an item of the kind) watched.</summary>
    Item,
    /// <summary>
    /// Something that may have changed everything: a config change, a restart, a restart required, the link to the server
    /// changing, or the event stream failing. Not about the item in particular.
    /// </summary>
    Everything
}
