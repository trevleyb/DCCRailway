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

    /// <summary>
    /// Loads the folder. <see cref="RailwayConfig.BaseDirectory"/> is the folder and <see cref="RailwayConfig.IsFolder"/> is true.
    /// Load changes the folder: it first finishes or discards a pending commit (<see cref="FolderWriter.Recover"/>), so callers
    /// must not run it at the same time as a <c>FolderWriter.Commit</c> on the same folder.
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">no such folder.</exception>
    /// <exception cref="JsonException">a file is not valid, or has an unsupported version.</exception>
    public static RailwayConfig Load(string folder) => Load(folder, null);

    /// <summary>As the public overload, and adds the text of each settings and list file it read to <paramref name="texts"/>, by file name.</summary>
    internal static RailwayConfig Load(string folder, Dictionary<string, string>? texts) {
        var full = Path.GetFullPath(folder);
        if (!Directory.Exists(full)) throw new DirectoryNotFoundException($"no such config folder '{folder}'.");

        FolderWriter.Recover(full);
        var settings = Read<Settings>(Path.Combine(full, ConfigKinds.RailwayFile), SettingsKeys, texts);
        var rules = Path.Combine(full, ConfigKinds.RulesFolder);
        var books = Directory.Exists(rules)
            ? Directory.GetFiles(rules, "*.rules").Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)
                       .Select(f => $"{ConfigKinds.RulesFolder}/{f}").ToList()
            : [];

        return new RailwayConfig {
            Name = settings?.Name,
            DefaultThrottleConnection = settings?.DefaultThrottleConnection,
            Connections = Items<Controller.Connections.Config.ConnectionConfig>(full, ConfigKind.Connections, texts),
            Locos = Items<LocoConfig>(full, ConfigKind.Locos, texts),
            Turnouts = Items<TurnoutConfig>(full, ConfigKind.Turnouts, texts),
            Lights = Items<LightConfig>(full, ConfigKind.Lights, texts),
            Sensors = Items<SensorConfig>(full, ConfigKind.Sensors, texts),
            Blocks = Items<BlockConfig>(full, ConfigKind.Blocks, texts),
            SignalSystems = Items<SignalSystemConfig>(full, ConfigKind.SignalSystems, texts),
            Signals = Items<MastConfig>(full, ConfigKind.Signals, texts),
            RuleBooks = books,
            RuleBookFiles = Rules.RuleLibrary.DeclaredNames(books, full),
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

    /// <exception cref="JsonException">an item is null.</exception>
    private static IReadOnlyList<T> Items<T>(string folder, ConfigKind kind, Dictionary<string, string>? texts) {
        var items = Read<ListFile<T>>(Path.Combine(folder, ConfigKinds.FileName(kind)), ListKeys, texts)?.Items ?? [];
        for (var i = 0; i < items.Count; i++) {
            if (items[i] is null) throw new JsonException($"{ConfigKinds.FileName(kind)}: item {i + 1} is null.");
        }
        return items;
    }

    private static readonly string[] ListKeys = ["version", "items"];
    private static readonly string[] SettingsKeys = ["version", "name", "defaultThrottleConnection"];

    private static T? Read<T>(string path, string[] allowedKeys, Dictionary<string, string>? texts) where T : class, IVersioned {
        if (!File.Exists(path)) return null;
        var name = Path.GetFileName(path);
        var text = File.ReadAllText(path);
        if (texts is not null) texts[name] = text;
        T? value;
        try {
            CheckTopLevel(name, text, allowedKeys);
            value = JsonSerializer.Deserialize<T>(text, ConfigLoader.Options);
        } catch (JsonException ex) when (!ex.Message.StartsWith(name + ":", StringComparison.Ordinal)) {
            throw new JsonException($"{name}: {ex.Message}", ex);
        }
        if (value is not null && value.Version != Version) {
            throw new JsonException($"{name}: unsupported version {value.Version}; expected {Version}.");
        }
        return value;
    }

    /// <summary>
    /// A file with no "version", or a top-level key outside the allowed set, is an error: read as
    /// an empty list it could be saved back and lose data.
    /// </summary>
    private static void CheckTopLevel(string name, string text, string[] allowed) {
        using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException($"{name}: expected a JSON object.");
        var keys = doc.RootElement.EnumerateObject().Select(p => p.Name).ToList();
        if (!keys.Contains("version", StringComparer.OrdinalIgnoreCase)) throw new JsonException($"{name}: missing \"version\".");
        var unknown = keys.FirstOrDefault(k => !allowed.Contains(k, StringComparer.OrdinalIgnoreCase));
        if (unknown is not null) throw new JsonException($"{name}: unknown top-level key \"{unknown}\"; expected {string.Join(", ", allowed.Select(a => $"\"{a}\""))}.");
    }
}
