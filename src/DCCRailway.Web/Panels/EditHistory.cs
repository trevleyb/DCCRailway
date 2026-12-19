using DCCRailway.Service.Config;
using DCCRailway.Web.State;

namespace DCCRailway.Web.Panels;

/// <summary>The editor's undo and redo, kept for the page visit: at most <see cref="Limit"/> steps, the oldest dropped first.</summary>
public sealed class EditHistory(PanelConfig start) {
    /// <summary>The most steps kept.</summary>
    public const int Limit = 100;

    private readonly LinkedList<PanelConfig> _undo = new();
    private readonly Stack<PanelConfig> _redo = new();

    public PanelConfig Current { get; private set; } = start ?? throw new ArgumentNullException(nameof(start));

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>A change: one step, unless <paramref name="next"/> is the same as now. It clears redo.</summary>
    public void Do(PanelConfig next) {
        ArgumentNullException.ThrowIfNull(next);
        if (Edits.Same(next, Current)) return;
        _undo.AddLast(Current);
        if (_undo.Count > Limit) _undo.RemoveFirst();
        _redo.Clear();
        Current = next;
    }

    public void Undo() {
        if (_undo.Last is not { } last) return;
        _undo.RemoveLast();
        _redo.Push(Current);
        Current = last.Value;
    }

    public void Redo() {
        if (!_redo.TryPop(out var next)) return;
        _undo.AddLast(Current);
        Current = next;
    }
}
