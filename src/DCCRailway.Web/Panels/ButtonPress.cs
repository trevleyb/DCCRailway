using DCCRailway.Common.Types;
using DCCRailway.Service.Config;

namespace DCCRailway.Web.Panels;

/// <summary>What a press of a panel button sends.</summary>
public static class ButtonPress {
    /// <summary>
    /// The turnouts to set when <paramref name="button"/> goes on (<paramref name="on"/> true) or off, in order: first the button's
    /// own turnouts (their <c>whenOn</c> or <c>whenOff</c>, left alone when that is unset), then the buttons it sets on the same
    /// panel, each going on or off by its own <c>whenOn</c> or <c>whenOff</c> and applied the same way, breadth first. Each button
    /// is visited at most once and each turnout set at most once, the first setting winning, so buttons that set each other end.
    /// </summary>
    public static IReadOnlyList<(string Turnout, DCCTurnoutState Position)> Plan(PanelConfig panel, PieceConfig button, bool on) {
        var plan = new List<(string, DCCTurnoutState)>();
        var set = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<PieceConfig>(ReferenceEqualityComparer.Instance) { button };
        var queue = new Queue<(PieceConfig Button, bool On)>([(button, on)]);
        while (queue.TryDequeue(out var next)) {
            foreach (var action in next.Button.Turnouts ?? []) {
                if ((next.On ? action.WhenOn : action.WhenOff) is { } word && set.Add(action.Turnout)) plan.Add((action.Turnout, PieceLook.Position(word)));
            }
            foreach (var action in next.Button.Buttons ?? []) {
                if ((next.On ? action.WhenOn : action.WhenOff) is not { } state) continue;
                var target = panel.Pieces.FirstOrDefault(p => p.Type == PieceTypes.Button && p.Name == action.Button);
                if (target is not null && visited.Add(target)) queue.Enqueue((target, state == "on"));
            }
        }
        return plan;
    }
}
