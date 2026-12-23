namespace DCCRailway.Web.Shell;

/// <summary>Asks the search row to take the focus: the phone's Find button in the heading bar, ⌘K or Ctrl K anywhere. One per
/// shell, cascaded by the layout.</summary>
public sealed class FindFocus {
    public event Action? Requested;

    public void Request() => Requested?.Invoke();
}
