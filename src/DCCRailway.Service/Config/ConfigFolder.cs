using System.Text.Json;
using System.Text.Json.Serialization;

namespace DCCRailway.Service.Config;

/// <summary>
/// A config folder: <c>railway.json</c> (settings), one <c>{ "version": 1, "items": [ ... ] }</c> file per
/// <see cref="ConfigKind"/>, and <c>rules/*.rules</c>. A missing list file is an empty list. A settings or list file's
/// header (the comments before its opening brace) is kept in <see cref="RailwayConfig.FileHeaders"/> and written back
/// with the file; comments anywhere else are not kept.
/// </summary>
public static class ConfigFolder {
    public const int Version = 1;

    private static readonly JsonSerializerOptions WriteOptions = new(JsonSerializerDefaults.Web) {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private interface IVersioned { int Version { get; } }

    private sealed record Settings(int Version = ConfigFolder.Version, string? Name = null, string? DefaultThrottleConnection = null,
        int? RouteStepMs = null, int? Port = null, DisplayConfig? Display = null) : IVersioned;

    private sealed record ListFile<T>(int Version = ConfigFolder.Version, IReadOnlyList<T>? Items = null) : IVersioned;

    /// <summary>A panel's file: the panel, with the file's version first.</summary>
    private sealed record PanelFile(int Version = ConfigFolder.Version, string? Id = null, string? Name = null, int Cols = 0, int Rows = 0,
        int? Order = null, string? Note = null, IReadOnlyList<PieceConfig>? Pieces = null) : IVersioned;

    /// <summary>
    /// Loads the folder. <see cref="RailwayConfig.BaseDirectory"/> is the folder and <see cref="RailwayConfig.IsFolder"/> is true.
    /// Load changes the folder: it first finishes or discards a pending commit (<see cref="FolderWriter.Recover"/>), so callers
    /// must not run it at the same time as a <c>FolderWriter.Commit</c> on the same folder.
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">no such folder.</exception>
    /// <exception cref="JsonException">a file is not valid, or has an unsupported version.</exception>
    public static RailwayConfig Load(string folder) => Load(folder, null);

    /// <summary>As the public overload, and adds the text of each settings and list file it read to <paramref name="texts"/>, by file name.</summary>
    /// <param name="recover">False to read only: an unfinished save is neither finished nor cleaned up, so a folder another
    /// owner may be saving to (the loaded layout, listed) is safe to read. What is read may then be the files from before it.</param>
    internal static RailwayConfig Load(string folder, Dictionary<string, string>? texts, bool recover = true) {
        var full = Path.GetFullPath(folder);
        if (!Directory.Exists(full)) throw new DirectoryNotFoundException($"no such config folder '{folder}'.");

        if (recover) FolderWriter.Recover(full);
        var headers = new Dictionary<string, string>(StringComparer.Ordinal);
        var settings = Read<Settings>(Path.Combine(full, ConfigKinds.RailwayFile), SettingsKeys, texts, headers);
        var rules = Path.Combine(full, ConfigKinds.RulesFolder);
        var books = Directory.Exists(rules)
            ? Directory.GetFiles(rules, "*.rules").Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)
                       .Select(f => $"{ConfigKinds.RulesFolder}/{f}").ToList()
            : [];

        return new RailwayConfig {
            Name = settings?.Name,
            DefaultThrottleConnection = settings?.DefaultThrottleConnection,
            RouteStepMs = settings?.RouteStepMs ?? RailwayConfig.DefaultRouteStepMs,
            Port = settings?.Port,
            Display = settings?.Display,
            Connections = Items<Controller.Connections.Config.ConnectionConfig>(full, ConfigKind.Connections, texts, headers),
            Locos = Items<LocoConfig>(full, ConfigKind.Locos, texts, headers),
            Turnouts = Items<TurnoutConfig>(full, ConfigKind.Turnouts, texts, headers),
            Lights = Items<LightConfig>(full, ConfigKind.Lights, texts, headers),
            Sensors = Items<SensorConfig>(full, ConfigKind.Sensors, texts, headers),
            Blocks = Items<BlockConfig>(full, ConfigKind.Blocks, texts, headers),
            SignalSystems = Items<SignalSystemConfig>(full, ConfigKind.SignalSystems, texts, headers),
            Signals = Items<MastConfig>(full, ConfigKind.Signals, texts, headers),
            Routes = Items<RouteConfig>(full, ConfigKind.Routes, texts, headers),
            Throttles = Items<ThrottleConfig>(full, ConfigKind.Throttles, texts, headers),
            Lines = Items<LineConfig>(full, ConfigKind.Lines, texts, headers),
            Stock = Items<StockConfig>(full, ConfigKind.Stock, texts, headers),
            Trains = Items<TrainConfig>(full, ConfigKind.Trains, texts, headers),
            Styles = Items<StyleConfig>(full, ConfigKind.Styles, texts, headers),
            Turntables = Items<TurntableConfig>(full, ConfigKind.Turntables, texts, headers),
            Panels = Panels(full, texts, headers),
            RuleBooks = books,
            RuleBookFiles = Rules.RuleLibrary.DeclaredNames(books, full),
            FileHeaders = headers,
            BaseDirectory = full,
            IsFolder = true,
        };
    }

    /// <summary>
    /// The files for <paramref name="kinds"/> (null: every kind, plus <c>railway.json</c>), as file name relative to the
    /// folder → content, each after its header (<see cref="RailwayConfig.FileHeaders"/>) if it has one. Rule books are not
    /// included: they are files of their own.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Serialise(RailwayConfig c, IReadOnlySet<ConfigKind>? kinds = null) {
        ArgumentNullException.ThrowIfNull(c);
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        if (kinds is null) files[ConfigKinds.RailwayFile] = Write(new Settings(Version, c.Name, c.DefaultThrottleConnection,
            c.RouteStepMs == RailwayConfig.DefaultRouteStepMs ? null : c.RouteStepMs, c.Port, c.Display is { IsEmpty: false } d ? d : null));
        if (kinds is null || kinds.Contains(ConfigKind.Panels)) {
            foreach (var p in c.Panels) {
                files[ConfigKinds.PanelFile(p.Id)] = Write(new PanelFile(Version, p.Id, p.Name, p.Cols, p.Rows, p.Order, p.Note, p.Pieces));
            }
        }
        foreach (var kind in ConfigKinds.ListKinds) {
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
                ConfigKind.Routes        => Write(new ListFile<RouteConfig>(Version, c.Routes)),
                ConfigKind.Throttles     => Write(new ListFile<ThrottleConfig>(Version, c.Throttles)),
                ConfigKind.Lines         => Write(new ListFile<LineConfig>(Version, c.Lines)),
                ConfigKind.Stock         => Write(new ListFile<StockConfig>(Version, c.Stock)),
                ConfigKind.Trains        => Write(new ListFile<TrainConfig>(Version, c.Trains)),
                ConfigKind.Styles        => Write(new ListFile<StyleConfig>(Version, c.Styles)),
                ConfigKind.Turntables    => Write(new ListFile<TurntableConfig>(Version, c.Turntables)),
                _                        => throw new ArgumentOutOfRangeException(nameof(kinds), kind, null)
            };
        }
        foreach (var name in files.Keys.ToList()) {
            if (c.FileHeaders.TryGetValue(name, out var header)) files[name] = header + files[name];
        }
        return files;
    }

    private static readonly JsonDocumentOptions ReadOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>
    /// The header of a settings or list file's <paramref name="text"/>: everything before its opening brace, when that is
    /// only blank lines and <c>//</c> or <c>/* */</c> comments; otherwise (no header, or text that isn't such an object) "".
    /// It is checked so that it can never make a file unloadable: the header followed by any object must still read, and the
    /// text after it must read on its own.
    /// </summary>
    public static string Header(string text) {
        ArgumentNullException.ThrowIfNull(text);
        var i = 0;
        while (i < text.Length) {
            if (text[i] is ' ' or '\t' or '\r' or '\n') {
                i++;
            } else if (text.AsSpan(i).StartsWith("//")) {
                var end = text.IndexOfAny(['\r', '\n'], i);
                if (end < 0) return "";
                i = end;
            } else if (text.AsSpan(i).StartsWith("/*")) {
                var end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0) return "";
                i = end + 2;
            } else {
                break;
            }
        }
        if (i == 0 || i >= text.Length || text[i] != '{') return "";
        var header = text[..i];
        return Reads(header + "{}") && Reads(text[i..]) ? header : "";

        static bool Reads(string json) {
            try {
                using var doc = JsonDocument.Parse(json, ReadOptions);
                return doc.RootElement.ValueKind == JsonValueKind.Object;
            } catch (JsonException) {
                return false;
            }
        }
    }

    /// <summary>
    /// The file's text as <see cref="File.ReadAllText(string)"/> gives it (a byte order mark is dropped), from one read,
    /// and whether it began with a UTF-8 byte order mark.
    /// </summary>
    internal static (string Text, bool Bom) ReadText(string path) {
        var bytes = File.ReadAllBytes(path);
        using var reader = new StreamReader(new MemoryStream(bytes), System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return (reader.ReadToEnd(), bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]));
    }

    /// <summary>
    /// What is kept in <see cref="RailwayConfig.FileHeaders"/> for a file: its <see cref="Header"/>, after a byte order
    /// mark (U+FEFF, written back as the mark) if the file began with one. "" when there is neither.
    /// </summary>
    internal static string StoredHeader(string text, bool bom) => (bom ? "\uFEFF" : "") + Header(text);

    private static string Write<T>(T value) => JsonSerializer.Serialize(value, WriteOptions) + "\n";

    /// <exception cref="JsonException">an item is null.</exception>
    private static IReadOnlyList<T> Items<T>(string folder, ConfigKind kind, Dictionary<string, string>? texts, Dictionary<string, string> headers) {
        var items = Read<ListFile<T>>(Path.Combine(folder, ConfigKinds.FileName(kind)), ListKeys, texts, headers)?.Items ?? [];
        for (var i = 0; i < items.Count; i++) {
            if (items[i] is null) throw new JsonException($"{ConfigKinds.FileName(kind)}: item {i + 1} is null.");
        }
        return items;
    }

    private static readonly string[] ListKeys = ["version", "items"];
    private static readonly string[] PanelKeys = ["version", "id", "name", "cols", "rows", "order", "note", "pieces"];

    /// <summary>
    /// Every <c>panels/*.json</c> file, in ordinal order of file name: one panel each. The text and header of each are kept under
    /// its path from the folder (<c>panels/yard.json</c>); a message names the file (<c>yard.json: ...</c>).
    /// </summary>
    /// <exception cref="JsonException">a file is not valid, has an unsupported version or an unknown key (in a piece too), has no id,
    /// or is not named after its id.</exception>
    private static IReadOnlyList<PanelConfig> Panels(string folder, Dictionary<string, string>? texts, Dictionary<string, string> headers) {
        var dir = Path.Combine(folder, ConfigKinds.PanelsFolder);
        if (!Directory.Exists(dir)) return [];
        var panels = new List<PanelConfig>();
        foreach (var path in Directory.GetFiles(dir, "*.json").Order(StringComparer.Ordinal)) {
            var name = Path.GetFileName(path);
            var file = Read<PanelFile>(path, PanelKeys, texts, headers, $"{ConfigKinds.PanelsFolder}/{name}");
            if (file is null) continue;
            if (string.IsNullOrEmpty(file.Id)) throw new JsonException($"{name}: missing \"id\".");
            // A save writes and deletes a panel by the file its id gives, so a file named otherwise would be left behind.
            var expected = ConfigKinds.PanelFile(file.Id);
            if (expected != $"{ConfigKinds.PanelsFolder}/{name}") throw new JsonException($"{name}: panel '{file.Id}' belongs in {expected}; rename the file");
            panels.Add(new PanelConfig(file.Id, file.Cols, file.Rows, file.Pieces ?? []) { Name = file.Name, Order = file.Order, Note = file.Note });
        }
        return panels;
    }
    private static readonly string[] SettingsKeys = ["version", "name", "defaultThrottleConnection", "routeStepMs", "port", "display"];

    /// <param name="key">The file's key in <paramref name="texts"/> and <paramref name="headers"/>: its path from the folder (default: its name).</param>
    private static T? Read<T>(string path, string[] allowedKeys, Dictionary<string, string>? texts, Dictionary<string, string> headers, string? key = null)
        where T : class, IVersioned {
        if (!File.Exists(path)) return null;
        var name = Path.GetFileName(path);
        key ??= name;
        var (text, bom) = ReadText(path);
        if (texts is not null) texts[key] = text;
        if (StoredHeader(text, bom) is { Length: > 0 } header) headers[key] = header;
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
