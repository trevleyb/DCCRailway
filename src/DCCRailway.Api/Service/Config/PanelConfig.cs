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


    /// <summary>Track: the block it paints.</summary>
    public string? Block { get; init; }

    /// <summary>A turnout piece: the turnout (for a 3-way or slip, the first).</summary>
    public string? Turnout { get; init; }

    /// <summary>A 3-way or slip: the second turnout. A 3-way's first sends trains left, its second right; a slip's first works its west end, its second its east end.</summary>
    public string? Turnout2 { get; init; }

    /// <summary>A slip: double (both curves) rather than single.</summary>
    public bool? Double { get; init; }

    /// <summary>Mirrored across the piece's own west–east axis, before it is turned.</summary>
    public bool? Flip { get; init; }

    /// <summary>A turnout piece: false hides its number in the marker on the points (null or true shows it).</summary>
    public bool? ShowNumber { get; init; }

    /// <summary>A switch or light piece: the light.</summary>
    public string? Light { get; init; }

    /// <summary>A light piece: the sensor it shows, instead of a light.</summary>
    public string? Sensor { get; init; }


    /// <summary>A button: pressed once, not toggled.</summary>
    public bool? SinglePress { get; init; }

    /// <summary>
    /// A light, switch, button or route: the words shown with it on the panel, in place of its own name (the light's, the route's,
    /// the button's). Null: its own name.
    /// </summary>
    public string? Label { get; init; }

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

    /// <summary>A turntable piece: the turntable it draws.</summary>
    public string? Turntable { get; init; }

    /// <summary>A link: the panel it leads to.</summary>
    public string? Panel { get; init; }

    /// <summary>Text: the words.</summary>
    public string? Text { get; init; }

    /// <summary>Text: the font size.</summary>
    public int? Size { get; init; }

    /// <summary>Text: bold.</summary>
    public bool? Bold { get; init; }

    /// <summary>Text: <c>left</c>, <c>centre</c> or <c>right</c>.</summary>
    public string? Align { get; init; }

    /// <summary>Text: wrapped to its width.</summary>
    public bool? Wrap { get; init; }

    /// <summary>The colour of track or words; for track it overrides the line's.</summary>
    public string? Color { get; init; }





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
    // Track
    public const string Straight = "straight", Diagonal = "diagonal", Corner = "corner", Curve = "curve", Crossing = "crossing";
    public const string TunnelMouth = "tunnel-mouth", Bridge = "bridge", EndT = "end-t", EndDot = "end-dot", Link = "link";
    // Turnouts
    public const string TurnoutLeft = "turnout-left", TurnoutRight = "turnout-right", Wye = "wye", ThreeWay = "three-way", Slip = "slip";
    // Controls
    public const string Route = "route", Switch = "switch", Button = "button", Light = "light";
    // Signals
    public const string Signal = "signal";
    // A turntable, drawn from its config (§10c)
    public const string Turntable = "turntable";
    // Scenery
    public const string Tree = "tree", Building = "building", Platform = "platform", Water = "water", Text = "text";

    public static readonly IReadOnlyList<string> All = [
        Straight, Diagonal, Corner, Curve, Crossing, TunnelMouth, Bridge, EndT, EndDot, Link,
        TurnoutLeft, TurnoutRight, Wye, ThreeWay, Slip,
        Route, Switch, Button, Light,
        Signal,
        Turntable,
        Tree, Building, Platform, Water, Text
    ];

    /// <summary>The types that are track, turnouts included: they take a line, a block, hidden and the track colour.</summary>
    public static readonly IReadOnlyList<string> Track =
        [Straight, Diagonal, Corner, Curve, Crossing, TunnelMouth, Bridge, EndT, EndDot, Link, TurnoutLeft, TurnoutRight, Wye, ThreeWay, Slip];

    /// <summary>The turnout types: they take a turnout.</summary>
    public static readonly IReadOnlyList<string> Turnouts = [TurnoutLeft, TurnoutRight, Wye, ThreeWay, Slip];

    /// <summary>The turnout types worked by two turnouts.</summary>
    public static readonly IReadOnlyList<string> TwoTurnouts = [ThreeWay, Slip];

    /// <summary>The types that may be more than one square.</summary>
    public static readonly IReadOnlyList<string> Resizable = [Turntable, Platform, Building, Water, Text];

    public static readonly IReadOnlyList<string> Aligns = ["left", "centre", "right"];
    public static readonly IReadOnlyList<string> TurnoutPositions = ["closed", "thrown"];
    public static readonly IReadOnlyList<string> ButtonStates = ["on", "off"];
}
