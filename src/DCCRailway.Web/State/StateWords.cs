using DCCRailway.Common.Types;
using DCCRailway.Service.Config;
using DCCRailway.Web.Components.Parts;

namespace DCCRailway.Web.State;

/// <summary>
/// The words a style uses for states (prototype §6), everywhere at once: chips, tables, the plan and the heading bar's power
/// button ask this. Words are as the prototype writes them ("Closed", "Not known"); <see cref="Lower"/> gives the form for
/// sentences and labels. A sensor's own words (<see cref="SensorConfig.Words"/>) win over the style's; a sensor that reads
/// Occupied / Free takes the block colours.
/// </summary>
public sealed class StateWords {
    private readonly (string Key, string On, string Off) _turnout, _sensor, _block, _light, _power;
    private readonly IReadOnlyDictionary<string, (string Key, string On, string Off)> _ownSensors;

    private StateWords(StyleWords words, IReadOnlyList<SensorConfig>? sensors) {
        _turnout = WordChoices.Find(words.Turnout ?? WordChoices.Default.Turnout, WordChoices.Turnout);
        _sensor = WordChoices.Find(words.Sensor ?? WordChoices.Default.Sensor, WordChoices.Sensor);
        _block = WordChoices.Find(words.Block ?? WordChoices.Default.Block, WordChoices.Block);
        _light = WordChoices.Find(words.Light ?? WordChoices.Default.Light, WordChoices.Light);
        _power = WordChoices.Find(words.Power ?? WordChoices.Default.Power, WordChoices.Power);
        NotKnown = WordChoices.Find(words.NotKnown ?? WordChoices.Default.NotKnown, WordChoices.NotKnown).On;
        _ownSensors = (sensors ?? []).Where(s => s.Words is not null && WordChoices.Sensor.Any(c => c.Key == s.Words))
                                     .GroupBy(s => s.Id, StringComparer.Ordinal)
                                     .ToDictionary(g => g.Key, g => WordChoices.Find(g.First().Words, WordChoices.Sensor), StringComparer.Ordinal);
    }

    /// <summary>The words <paramref name="style"/> uses (Cobalt's where it names none), with each sensor's own from <paramref name="sensors"/>.</summary>
    public static StateWords Of(StyleConfig style, IReadOnlyList<SensorConfig>? sensors = null) {
        ArgumentNullException.ThrowIfNull(style);
        return new StateWords(style.Words ?? WordChoices.Default, sensors);
    }

    /// <summary>Cobalt's words.</summary>
    public static readonly StateWords Default = new(WordChoices.Default, null);

    /// <summary>The word for a state that is not known.</summary>
    public string NotKnown { get; }

    public string Turnout(DCCTurnoutState? position) => position switch {
        DCCTurnoutState.Closed => _turnout.On, DCCTurnoutState.Thrown => _turnout.Off, _ => NotKnown
    };

    public string Sensor(string sensorId, bool? active) => Pair(SensorWords(sensorId), active);

    /// <summary>The sensor's lamp: for Occupied / Free words amber occupied and green free (the block colours), otherwise green
    /// on and red off; grey not known.</summary>
    public LampState SensorLamp(string sensorId, bool? active) => active switch {
        null => LampState.Unknown,
        true => SensorWords(sensorId).Key == "occupied-free" ? LampState.Occupied : LampState.On,
        false => SensorWords(sensorId).Key == "occupied-free" ? LampState.On : LampState.Off,
    };

    public string Block(bool? occupied) => Pair(_block, occupied);
    public string Light(bool? on) => Pair(_light, on);
    public string Power(bool? on) => Pair(_power, on);

    /// <summary>A word as it goes in a sentence or a label: lower case ("not known"); "?" stays "?".</summary>
    public static string Lower(string word) => word.ToLowerInvariant();

    private (string Key, string On, string Off) SensorWords(string sensorId) => _ownSensors.TryGetValue(sensorId, out var own) ? own : _sensor;

    private string Pair((string Key, string On, string Off) words, bool? on) => on switch { true => words.On, false => words.Off, null => NotKnown };
}
