using System.Text.Json.Serialization;

namespace DCCRailway.Service.Config;

/// <summary>
/// A panel: a grid of <paramref name="Cols"/> by <paramref name="Rows"/> squares (1 to 200 each) and the pieces placed on it. Kept
/// in its own file, <see cref="ConfigKinds.PanelFile"/>. A layout is a set of linked panels.
/// </summary>
public sealed record PanelConfig(string Id, int Cols, int Rows, IReadOnlyList<PieceConfig> Pieces) {
    /// <summary>A display name (optional, omitted from the file when absent); the id is shown when there is none.</summary>
    public string? Name { get; init; }

    /// <summary>Where it comes among the panels (optional; lower first, then by id).</summary>
    public int? Order { get; init; }

    /// <summary>A note for people (optional, omitted from the file when absent). It never affects the railway.</summary>
    public string? Note { get; init; }

    public const int MaxSize = 200;
}

/// <summary>
/// One piece on a panel, at <paramref name="Col"/> and <paramref name="Row"/> counted from 0 at the top left. What a piece is and
/// which fields it uses is its <paramref name="Type"/> (<see cref="PieceTypes"/>); every other field is optional and left out of
/// the file when null. An unknown key is refused, so a misspelt field (<c>colour</c>) is never silently lost.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PieceConfig(string Type, int Col, int Row) {
    /// <summary>Squares across (null: 1).</summary>
    public int? Width { get; init; }

    /// <summary>Squares down (null: 1).</summary>
    public int? Height { get; init; }

    /// <summary>Degrees clockwise, 0 to 315 in steps of 45 (null: 0).</summary>
    public int? Rotation { get; init; }

    /// <summary>Drawing order: a higher layer is drawn over a lower one (null: as listed).</summary>
    public int? Layer { get; init; }

    /// <summary>0 to 1 (null: 1).</summary>
    public double? Opacity { get; init; }

    /// <summary>Track: the line (<see cref="LineConfig"/>) it belongs to.</summary>
    public string? Line { get; init; }

    /// <summary>Track: drawn as hidden track.</summary>
    public bool? Hidden { get; init; }

    /// <summary>Straight track: <c>arrow</c>, <c>terminator</c>, <c>platform</c>, <c>bridge</c> or <c>tunnel</c>.</summary>
    public string? Style { get; init; }

    /// <summary>Track: the block it paints.</summary>
    public string? Block { get; init; }

    /// <summary>A turnout piece or turnout button: the turnout.</summary>
    public string? Turnout { get; init; }

    /// <summary>A turnout button: lit when the turnout is <c>normal</c> or <c>thrown</c>.</summary>
    public string? LitWhen { get; init; }

    /// <summary>A button: pressed once, not toggled.</summary>
    public bool? SinglePress { get; init; }

    /// <summary>A button's name, unique among the panel's buttons, so other buttons can set it.</summary>
    public string? Name { get; init; }

    /// <summary>A button: the turnouts it sets when it goes on and off.</summary>
    public IReadOnlyList<PieceTurnoutAction>? Turnouts { get; init; }

    /// <summary>A button: the other buttons on the panel it sets when it goes on and off.</summary>
    public IReadOnlyList<PieceButtonAction>? Buttons { get; init; }

    /// <summary>A signal piece: the signal.</summary>
    public string? Signal { get; init; }

    /// <summary>A route button: the route.</summary>
    public string? Route { get; init; }

    /// <summary>A link: the panel it leads to.</summary>
    public string? Panel { get; init; }

    /// <summary>A label or text: the words.</summary>
    public string? Text { get; init; }

    /// <summary>A label or text: the font size.</summary>
    public int? Size { get; init; }

    /// <summary>Text: bold.</summary>
    public bool? Bold { get; init; }

    /// <summary>Text: <c>left</c>, <c>centre</c> or <c>right</c>.</summary>
    public string? Align { get; init; }

    /// <summary>Text: wrapped to its width.</summary>
    public bool? Wrap { get; init; }

    /// <summary>The colour of track, words or a line; for track it overrides the line's.</summary>
    public string? Color { get; init; }

    /// <summary>The colour inside a shape, label or text.</summary>
    public string? Fill { get; init; }

    /// <summary>The colour of an edge.</summary>
    public string? BorderColor { get; init; }

    /// <summary>Track: the colour of an arrow or terminator end.</summary>
    public string? EndColor { get; init; }

    /// <summary>A shape's edge, or a line's thickness.</summary>
    public int? BorderWidth { get; init; }

    /// <summary>A rectangle's corner radius.</summary>
    public int? Radius { get; init; }
}

/// <summary>What a button does to a turnout: the position when it goes on and when it goes off (<c>closed</c> or <c>thrown</c>; null: leave it).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PieceTurnoutAction(string Turnout) {
    public string? WhenOn { get; init; }
    public string? WhenOff { get; init; }
}

/// <summary>What a button does to another button on its panel: <c>on</c> or <c>off</c> when it goes on and off (null: leave it).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PieceButtonAction(string Button) {
    public string? WhenOn { get; init; }
    public string? WhenOff { get; init; }
}

/// <summary>The piece types and the values their fields take.</summary>
public static class PieceTypes {
    public const string Straight = "straight", Corner = "corner", TurnoutLeft = "turnout-left", TurnoutRight = "turnout-right";
    public const string TurnoutButton = "turnout-button", Button = "button", Label = "label", Text = "text";
    public const string Rectangle = "rectangle", Circle = "circle", Line = "line", Signal = "signal", Route = "route", Link = "link";

    public static readonly IReadOnlyList<string> All =
        [Straight, Corner, TurnoutLeft, TurnoutRight, TurnoutButton, Button, Label, Text, Rectangle, Circle, Line, Signal, Route, Link];

    /// <summary>The types that are track: they take a line, a block, hidden and the track colours.</summary>
    public static readonly IReadOnlyList<string> Track = [Straight, Corner, TurnoutLeft, TurnoutRight];

    public static readonly IReadOnlyList<string> Styles = ["arrow", "terminator", "platform", "bridge", "tunnel"];
    public static readonly IReadOnlyList<string> LitWhen = ["normal", "thrown"];
    public static readonly IReadOnlyList<string> Aligns = ["left", "centre", "right"];
    public static readonly IReadOnlyList<string> TurnoutPositions = ["closed", "thrown"];
    public static readonly IReadOnlyList<string> ButtonStates = ["on", "off"];
}
