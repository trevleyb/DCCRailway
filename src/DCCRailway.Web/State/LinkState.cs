namespace DCCRailway.Web.State;

/// <summary>
/// The web app's link to the railway. Only while it is <see cref="Live"/> does the snapshot say what the server reported; in
/// every other state the UI shows everything as not known.
/// </summary>
public enum LinkState {
    /// <summary>Not reading events yet.</summary>
    Connecting,

    /// <summary>Reading events from a server that is answering.</summary>
    Live,

    /// <summary>The server is not answering, or the event stream failed.</summary>
    Lost,

    /// <summary>A restart failed: no service runs until one succeeds (<see cref="RailwayState.LinkReason"/> says why).</summary>
    RestartRequired
}
