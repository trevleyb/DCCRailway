using System.Text.Json;
using System.Text.Json.Serialization;

namespace DCCRailway.Service.Config;

/// <summary>
/// A config folder: <c>railway.json</c> (settings), one <c>{ "version": 1, "items": [ ... ] }</c> file per
/// <see cref="ConfigKind"/>, and <c>rules/*.rules</c>. A missing list file is an empty list.
/// </summary>
public static class ConfigFolder {
    public const int Version = 1;

    private static readonly JsonSerializerOptions WriteOptions = new(JsonSerializerDefaults.Web) {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private interface IVersioned { int Version { get; } }

    private sealed record Settings(int Version = ConfigFolder.Version, string? Name = null, string? DefaultThrottleConnection = null) : IVersioned;

    private sealed record ListFile<T>(int Version = ConfigFolder.Version, IReadOnlyList<T>? Items = null) : IVersioned;

    /// <summary>Loads the folder. <see cref="RailwayConfig.BaseDirectory"/> is the folder and <see cref="RailwayConfig.IsFolder"/> is true.</summary>
    /// <exception cref="DirectoryNotFoundException">no such folder.</exception>
    /// <exception cref="JsonException">a file is not valid, or has an unsupported version.</exception>
    public static RailwayConfig Load(string folder) {
        var full = Path.GetFullPath(folder);
        if (!Directory.Exists(full)) throw new DirectoryNotFoundException($"no such config folder '{folder}'.");

        var settings = Read<Settings>(Path.Combine(full, ConfigKinds.RailwayFile));
        var rules = Path.Combine(full, ConfigKinds.RulesFolder);
        var books = Directory.Exists(rules)
            ? Directory.GetFiles(rules, "*.rules").Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)
                       .Select(f => $"{ConfigKinds.RulesFolder}/{f}").ToList()
            : [];

        return new RailwayConfig {
            Name = settings?.Name,
            DefaultThrottleConnection = settings?.DefaultThrottleConnection,
            Connections = Items<Controller.Connections.Config.ConnectionConfig>(full, ConfigKind.Connections),
            Locos = Items<LocoConfig>(full, ConfigKind.Locos),
            Turnouts = Items<TurnoutConfig>(full, ConfigKind.Turnouts),
            Lights = Items<LightConfig>(full, ConfigKind.Lights),
            Sensors = Items<SensorConfig>(full, ConfigKind.Sensors),
            Blocks = Items<BlockConfig>(full, ConfigKind.Blocks),
            SignalSystems = Items<SignalSystemConfig>(full, ConfigKind.SignalSystems),
            Signals = Items<MastConfig>(full, ConfigKind.Signals),
            RuleBooks = books,
            BaseDirectory = full,
            IsFolder = true,
        };
    }

    /// <summary>
    /// The files for <paramref name="kinds"/> (null: every kind, plus <c>railway.json</c>), as file name relative to the
    /// folder → content. Rule books are not included: they are files of their own.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Serialise(RailwayConfig c, IReadOnlySet<ConfigKind>? kinds = null) {
        ArgumentNullException.ThrowIfNull(c);
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        if (kinds is null) files[ConfigKinds.RailwayFile] = Write(new Settings(Version, c.Name, c.DefaultThrottleConnection));
        foreach (var kind in Enum.GetValues<ConfigKind>()) {
            if (kinds is not null && !kinds.Contains(kind)) continue;
            files[ConfigKinds.FileName(kind)] = kind switch {
                ConfigKind.Connections   => Write(new ListFile<Controller.Connections.Config.ConnectionConfig>(Version, c.Connections)),
                ConfigKind.Locos         => Write(new ListFile<LocoConfig>(Version, c.Locos)),
                ConfigKind.Turnouts      => Write(new ListFile<TurnoutConfig>(Version, c.Turnouts)),
                ConfigKind.Lights        => Write(new ListFile<LightConfig>(Version, c.Lights)),
                ConfigKind.Sensors       => Write(new ListFile<SensorConfig>(Version, c.Sensors)),
                ConfigKind.Blocks        => Write(new ListFile<BlockConfig>(Version, c.Blocks)),
                ConfigKind.SignalSystems => Write(new ListFile<SignalSystemConfig>(Version, c.SignalSystems)),
                ConfigKind.Signals       => Write(new ListFile<MastConfig>(Version, c.Signals)),
                _                        => throw new ArgumentOutOfRangeException(nameof(kinds), kind, null)
            };
        }
        return files;
    }

    private static string Write<T>(T value) => JsonSerializer.Serialize(value, WriteOptions) + "\n";

    private static IReadOnlyList<T> Items<T>(string folder, ConfigKind kind) =>
        Read<ListFile<T>>(Path.Combine(folder, ConfigKinds.FileName(kind)))?.Items ?? [];

    private static T? Read<T>(string path) where T : class, IVersioned {
        if (!File.Exists(path)) return null;
        var value = JsonSerializer.Deserialize<T>(File.ReadAllText(path), ConfigLoader.Options);
        if (value is not null && value.Version != Version) {
            throw new JsonException($"{Path.GetFileName(path)}: unsupported version {value.Version}; expected {Version}.");
        }
        return value;
    }
}
