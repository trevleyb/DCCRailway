using System.Text.Json;
using System.Text.Json.Nodes;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Service.Api;

namespace DCCRailway.Service.Config;

/// <summary>
/// The layouts kept under one root folder (<c>dcc-server --layouts &lt;root&gt;</c>). A layout is a sub-folder whose name does
/// not start with a dot and that holds <c>railway.json</c>, a list file or a <c>rules</c> folder. The one loaded last is named in
/// <c>&lt;root&gt;/.last-layout</c>.
/// </summary>
public sealed class LayoutFolders(string root) {
    /// <summary>The file naming the layout loaded last: one line, outside every layout.</summary>
    public const string LastLayoutFile = ".last-layout";

    /// <summary>The longest folder name a new layout may have.</summary>
    public const int MaxNameLength = 64;

    private static readonly JsonDocumentOptions ReadOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    private static readonly StringComparison NameComparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>The root folder, as a full path.</summary>
    public string Root { get; } = Path.GetFullPath(root ?? throw new ArgumentNullException(nameof(root)));

    /// <summary>The layouts' folder names, sorted ignoring case.</summary>
    public IReadOnlyList<string> Names() {
        if (!Directory.Exists(Root)) return [];
        return Directory.GetDirectories(Root).Select(Path.GetFileName).OfType<string>()
            .Where(n => !n.StartsWith('.') && IsLayout(Path.Combine(Root, n)))
            .Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Why <paramref name="name"/> cannot be a layout's folder name; null when it can.</summary>
    public static string? NameProblem(string? name) {
        if (string.IsNullOrWhiteSpace(name)) return "Give the layout a folder name";
        if (name.Contains('/') || name.Contains('\\') || name.StartsWith('.')) return "A folder name cannot contain / or \\ or start with a dot";
        if (name.Length > MaxNameLength) return $"A folder name is at most {MaxNameLength} characters";
        return null;
    }

    /// <summary>The full path of the layout <paramref name="name"/> (which need not exist).</summary>
    /// <exception cref="ArgumentException">not a folder name (<see cref="NameProblem"/>).</exception>
    public string PathOf(string name) {
        if (NameProblem(name) is { } problem) throw new ArgumentException(problem, nameof(name));
        return Path.Combine(Root, name);
    }

    /// <summary>The layout of that name, as it is spelt on disk; null when there is none.</summary>
    public string? Find(string name) =>
        NameProblem(name) is null ? Names().FirstOrDefault(n => string.Equals(n, name, NameComparison)) : null;

    /// <summary>The layout named in <see cref="LastLayoutFile"/>, if it is still a layout; null otherwise.</summary>
    public string? LastLoaded() {
        try {
            var name = File.ReadAllText(Path.Combine(Root, LastLayoutFile)).Trim();
            return Find(name);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return null;
        }
    }

    /// <summary>Notes <paramref name="name"/> as the layout loaded last: written to a temporary file, then moved over the old one.</summary>
    public void RememberLoaded(string name) {
        var file = Path.Combine(Root, LastLayoutFile);
        var temp = file + ".tmp";
        File.WriteAllText(temp, name + "\n");
        File.Move(temp, file, overwrite: true);
    }

    /// <summary>What the list of layouts says of <paramref name="name"/>; <paramref name="currentFolder"/> is the full path loaded now.</summary>
    public LayoutInfo Describe(string name, ConnectionPluginRegistry plugins, string currentFolder) {
        var path = PathOf(name);
        var (config, errors) = ConfigStore.Inspect(path, plugins);
        var current = string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(currentFolder)), path, NameComparison);
        var connections = config?.Connections ?? [];
        return new LayoutInfo(name, NameIn(path), Saved(path), errors.Count == 0, errors.Count == 0 ? null : errors[0].Text, current) {
            Problems = errors.Select(e => e.Text).ToList(),
            Plugins = connections.Select(c => c.Plugin).ToList(),
            Aius = connections.Sum(AiusOf)
        };
    }

    /// <summary>How many AIUs a connection reads: the length of its settings' <c>aiu</c> list (NCE), else none.</summary>
    private static int AiusOf(DCCRailway.Controller.Connections.Config.ConnectionConfig c) =>
        c.Settings is { ValueKind: System.Text.Json.JsonValueKind.Object } s && s.TryGetProperty("aiu", out var list) && list.ValueKind == System.Text.Json.JsonValueKind.Array
            ? list.GetArrayLength() : 0;

    /// <summary>
    /// Makes the layout <paramref name="name"/>: a copy of <paramref name="copyOf"/> (every file and folder, links not followed),
    /// or a new one holding only <c>railway.json</c>. <paramref name="layoutName"/>, when given, is its <c>railway.json</c> name.
    /// Returns its folder name.
    /// </summary>
    /// <exception cref="ArgumentException">not a folder name.</exception>
    /// <exception cref="InvalidOperationException">a layout of that name exists, or <paramref name="copyOf"/> does not.</exception>
    public string Create(string name, string? layoutName, string? copyOf) {
        var path = PathOf(name);
        if (Find(name) is not null || Directory.Exists(path)) throw new InvalidOperationException($"A layout called '{name}' already exists");
        string? source = null;
        if (copyOf is not null) {
            source = Find(copyOf) is { } found ? Path.Combine(Root, found) : throw new InvalidOperationException($"There is no layout '{copyOf}'");
        }
        Directory.CreateDirectory(Root);
        var settings = Path.Combine(path, ConfigKinds.RailwayFile);
        try {
            if (source is null) {
                Directory.CreateDirectory(path);
                var json = new JsonObject { ["version"] = 1 };
                if (layoutName is not null) json["name"] = layoutName;
                File.WriteAllText(settings, json.ToJsonString(WriteOptions) + "\n");
            } else {
                CopyFolder(source, path);
                if (layoutName is not null) SetName(settings, layoutName);
            }
        } catch {
            try {
                if (Directory.Exists(path)) Directory.Delete(path, true);
            } catch (Exception) {
                // the first failure is the one to report
            }
            throw;
        }
        return name;
    }

    private static bool IsLayout(string folder) =>
        File.Exists(Path.Combine(folder, ConfigKinds.RailwayFile))
        || ConfigKinds.ListKinds.Any(k => File.Exists(Path.Combine(folder, ConfigKinds.FileName(k))))
        || Directory.Exists(Path.Combine(folder, ConfigKinds.RulesFolder))
        || Directory.Exists(Path.Combine(folder, ConfigKinds.PanelsFolder));

    private static string? NameIn(string folder) {
        try {
            var node = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, ConfigKinds.RailwayFile)), documentOptions: ReadOptions);
            return node?["name"] is JsonValue v && v.TryGetValue<string>(out var name) ? name : null;
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) {
            return null;
        }
    }

    private static DateTimeOffset? Saved(string folder) {
        var files = Directory.GetFiles(folder, "*.json").AsEnumerable();
        var rules = Path.Combine(folder, ConfigKinds.RulesFolder);
        if (Directory.Exists(rules)) files = files.Concat(Directory.GetFiles(rules, "*.rules"));
        var times = files.Select(File.GetLastWriteTimeUtc).ToList();
        return times.Count == 0 ? null : new DateTimeOffset(times.Max());
    }

    /// <summary>Copies every file and folder of <paramref name="from"/>; a link is not followed (it is skipped).</summary>
    private static void CopyFolder(string from, string to) {
        Directory.CreateDirectory(to);
        foreach (var entry in new DirectoryInfo(from).EnumerateFileSystemInfos()) {
            if (entry.LinkTarget is not null) continue;
            var target = Path.Combine(to, entry.Name);
            if (entry is DirectoryInfo) CopyFolder(entry.FullName, target);
            else File.Copy(entry.FullName, target);
        }
    }

    /// <summary>Sets <c>name</c> in a <c>railway.json</c>, keeping its header (or makes one holding only the version and name).</summary>
    private static void SetName(string settings, string layoutName) {
        var text = File.Exists(settings) ? File.ReadAllText(settings) : "";
        var header = ConfigFolder.Header(text);
        var node = text.Length == 0 ? null : JsonNode.Parse(text, documentOptions: ReadOptions) as JsonObject;
        node ??= new JsonObject { ["version"] = 1 };
        node["name"] = layoutName;
        File.WriteAllText(settings, header + node.ToJsonString(WriteOptions) + "\n");
    }
}
