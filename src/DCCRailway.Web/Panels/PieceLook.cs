using DCCRailway.Service.Topology;
using DCCRailway.Common.Types;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Web.State;

namespace DCCRailway.Web.Panels;

/// <summary>What a piece's block is: no block, clear, occupied, or not known.</summary>
public enum Occupancy { None, Clear, Occupied, NotKnown }

/// <summary>What a turnout piece shows: only ever what the server has reported, or "changing" while a command of ours is out.</summary>
public enum TurnoutShown { Closed, Thrown, NotKnown, Changing }

/// <summary>What a panel button shows, worked out from its turnouts.</summary>
public enum ButtonShown { On, Off, NotKnown }

/// <summary>How a track piece is drawn: its ink, its width, dashed when hidden, its outline, its block's state and train tag.</summary>
public sealed record TrackLook(string Stroke, double Width, bool Dashed, string? Border, Occupancy Occupied, string? Tag) {
    /// <summary>Drawn fainter: hidden track and tunnels, which a train runs through out of sight.</summary>
    public bool Faint { get; init; }
}

/// <summary>
/// How a turnout piece is drawn: what it shows, the leg it has set (null unless closed or thrown), its words, and the leg a set
/// route runs over (null when no set route names it).
/// </summary>
public sealed record TurnoutLook(TurnoutShown Shown, LegKind? Set, string Words, LegKind? RouteLeg);

/// <summary>
/// How pieces look, from the snapshot alone: never a state the server has not reported. A null snapshot (none yet) is not known.
/// </summary>
public static class PieceLook {
    /// <summary>Track ink when neither the piece nor its line gives one.</summary>
    public const string Ink = Svg.Ink;

    /// <summary>A line's place on a metro map: <c>main-1</c> is westbound, <c>main-2</c> eastbound, every other line <c>other</c>.</summary>
    public static string PlanSlot(string lineId) => lineId is "main-1" or "main-2" ? lineId : "other";

    /// <summary>Track width when the piece names no line the layout has.</summary>
    public const double DefaultWidth = 4;

    public static TrackLook Track(RailwaySnapshot? s, LinkState link, PieceConfig piece) {
        var line = piece.Line is { } id && s is not null ? LineConfig.Effective(s.Config.Lines).FirstOrDefault(l => l.Id == id) : null;
        // A line's colour is the fallback of a metro style's colour for its slot (StyleTokens): a lines style declares none.
        var stroke = piece.Color ?? (line is null ? Ink : $"var(--dcc-plan-{PlanSlot(line.Id)}, {line.Color})");
        var width = line?.Width ?? DefaultWidth;
        var faint = Out(piece) is not null;
        if (piece.Block is not { } blockId) return new TrackLook(stroke, width, faint, piece.BorderColor, Occupancy.None, null) { Faint = faint };
        var block = link == LinkState.Live ? s?.Blocks.FirstOrDefault(b => b.Id == blockId) : null;
        var occupied = block?.Occupied switch { true => Occupancy.Occupied, false => Occupancy.Clear, null => Occupancy.NotKnown };
        return new TrackLook(stroke, width, faint, piece.BorderColor, occupied, block?.Tag) { Faint = faint };
    }

    /// <summary>Where track is out of sight, in words: <c>in a tunnel</c>, <c>on hidden track</c>; null when it is in view.</summary>
    public static string? Out(PieceConfig piece) => piece.Style == "tunnel" ? "in a tunnel" : piece.Hidden == true ? "on hidden track" : null;

    public static TurnoutLook Turnout(RailwaySnapshot? s, LinkState link, PieceConfig piece, bool inFlight) {
        if (link != LinkState.Live || s is null) return new TurnoutLook(TurnoutShown.NotKnown, null, "not known", null);
        if (inFlight) return new TurnoutLook(TurnoutShown.Changing, null, "changing", null);
        var position = piece.Turnout is { } id ? s.Turnouts.FirstOrDefault(t => t.Id == id)?.Position : null;
        var routeLeg = RouteLeg(s, piece.Turnout);
        return position switch {
            DCCTurnoutState.Closed => new TurnoutLook(TurnoutShown.Closed, LegKind.Through, "closed", routeLeg),
            DCCTurnoutState.Thrown => new TurnoutLook(TurnoutShown.Thrown, LegKind.Diverging, "thrown", routeLeg),
            _ => new TurnoutLook(TurnoutShown.NotKnown, null, "not known", null)
        };
    }

    /// <summary>
    /// On when the button has turnouts with a <c>whenOn</c> and every one is there; not known when any is not known or the link
    /// is down; off otherwise, and always off for a button with no <c>whenOn</c> turnout.
    /// </summary>
    public static ButtonShown Button(RailwaySnapshot? s, LinkState link, PieceConfig piece) {
        var wanted = (piece.Turnouts ?? []).Where(a => a.WhenOn is not null).ToList();
        if (wanted.Count == 0) return ButtonShown.Off;
        if (link != LinkState.Live || s is null) return ButtonShown.NotKnown;
        var on = true;
        foreach (var action in wanted) {
            var position = s.Turnouts.FirstOrDefault(t => t.Id == action.Turnout)?.Position;
            if (position is not (DCCTurnoutState.Closed or DCCTurnoutState.Thrown)) return ButtonShown.NotKnown;
            if (position != Position(action.WhenOn!)) on = false;
        }
        return on ? ButtonShown.On : ButtonShown.Off;
    }

    /// <summary>Whether a turnout button is lit: its turnout closed and <c>litWhen</c> normal (or unset), or thrown and <c>litWhen</c> thrown.</summary>
    public static bool Lit(TurnoutShown shown, string? litWhen) =>
        (shown == TurnoutShown.Closed && litWhen is null or "normal") || (shown == TurnoutShown.Thrown && litWhen == "thrown");

    /// <summary>A piece's turnout position word as a state: <c>thrown</c> is thrown, anything else closed.</summary>
    public static DCCTurnoutState Position(string word) => word == "thrown" ? DCCTurnoutState.Thrown : DCCTurnoutState.Closed;

    private static LegKind? RouteLeg(RailwaySnapshot s, string? turnout) {
        if (turnout is null) return null;
        foreach (var route in s.Routes.Where(r => r.State == RouteState.Active)) {
            var step = s.Config.Routes.FirstOrDefault(r => r.Id == route.Id)?.Turnouts.FirstOrDefault(t => t.Turnout == turnout);
            if (step is not null) return step.Position == "thrown" ? LegKind.Diverging : LegKind.Through;
        }
        return null;
    }
}
