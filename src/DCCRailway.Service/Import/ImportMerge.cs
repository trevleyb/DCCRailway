using System.Text.RegularExpressions;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Import;

/// <summary>
/// How the layout importers (DCCPanelController and JMRI panel files) merge a proposed item into one the layout already has: the
/// file's fields replace the old ones and everything the user added is kept. Also the notices both give.
/// </summary>
public static partial class ImportMerge {
    public static SensorConfig Sensor(SensorConfig old, SensorConfig p) =>
        old with { Connection = p.Connection, Number = p.Number, Aiu = p.Aiu, Name = p.Name, Area = p.Area };

    /// <summary>A feedback sensor the file does not give is kept: the user may have set one.</summary>
    public static TurnoutConfig Turnout(TurnoutConfig old, TurnoutConfig p) =>
        old with { Connection = p.Connection, Address = p.Address, Name = p.Name, Area = p.Area, Feedback = p.Feedback ?? old.Feedback };

    public static LightConfig Light(LightConfig old, LightConfig p) =>
        old with { Connection = p.Connection, Address = p.Address, Name = p.Name, Area = p.Area };

    /// <summary>A detector the file does not give is kept: the user may have assigned one since the last import.</summary>
    public static BlockConfig Block(BlockConfig old, BlockConfig p) =>
        old with { Sensors = p.Sensors.Count > 0 ? p.Sensors : old.Sensors, Name = p.Name, Area = p.Area };

    public static RouteConfig Route(RouteConfig old, RouteConfig p) =>
        old with { Turnouts = p.Turnouts, Name = p.Name, Area = p.Area };

    /// <summary>A signal keeps its rule book, its label setting and a note the file does not give.</summary>
    public static MastConfig Mast(MastConfig old, MastConfig p) =>
        old with { System = p.System, Heads = p.Heads, Name = p.Name, Area = p.Area, Note = p.Note ?? old.Note };

    /// <summary>A signal system keeps its note.</summary>
    public static SignalSystemConfig SignalSystem(SignalSystemConfig old, SignalSystemConfig p) => old with { Aspects = p.Aspects };

    /// <summary>Whether a turnout's name says it drives a yard signal's lamp.</summary>
    public static bool IsYardSignal(string? name) => YardSignal().IsMatch(name ?? "");

    /// <summary>The notice the import wizard offers "Make them signals" on.</summary>
    public static ImportNotice LampsNotice(IReadOnlyList<string> ids) =>
        new($"{ids.Count} turnouts named Yard Signal look like signal lamps", ConfigKind.Turnouts, ids);

    /// <summary>The notice for blocks whose detector was not imported.</summary>
    public static ImportNotice LostDetectorNotice(IReadOnlyList<string> ids) =>
        new(ids.Count == 1 ? "1 block lost its detector: its sensor was not imported"
            : $"{ids.Count} blocks lost their detector: their sensors were not imported", ConfigKind.Blocks, ids);

    [GeneratedRegex(@"yard[\s-]*signal", RegexOptions.IgnoreCase)]
    private static partial Regex YardSignal();
}
