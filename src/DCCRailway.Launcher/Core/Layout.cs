using System.Text.Json;

namespace DCCRailway.Launcher.Core;

/// <summary>What the launcher reads of a layout folder: its name and port (<c>railway.json</c>) and how each connection links to its
/// command station (<c>connections.json</c>). Comments and trailing commas are allowed, as the server allows them.</summary>
public sealed record Layout(string Folder, string? Name, int? Port, IReadOnlyList<LayoutConnection> Connections) {
    private static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>Whether the folder is a layout (it has <c>railway.json</c>).</summary>
    public static bool IsLayout(string? folder) => folder is { Length: > 0 } && File.Exists(Path.Combine(folder, "railway.json"));

    /// <summary>The layouts in a folder: each folder in it with <c>railway.json</c>, by folder name; one that cannot be read is
    /// still offered, with no name. None when the folder is not there.</summary>
    public static IReadOnlyList<Layout> In(string? folder) {
        if (folder is not { Length: > 0 } || !Directory.Exists(folder)) return [];
        var found = new List<Layout>();
        try {
            foreach (var dir in Directory.EnumerateDirectories(folder).Order(StringComparer.OrdinalIgnoreCase)) {
                if (!IsLayout(dir)) continue;
                try {
                    found.Add(Read(dir));
                } catch (InvalidDataException) {
                    found.Add(new Layout(dir, null, null, []));
                }
            }
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // a folder that cannot be listed offers what was found
        }
        return found;
    }

    /// <summary>The layout in the folder.</summary>
    /// <exception cref="InvalidDataException">railway.json or connections.json is not readable JSON; the message names the file.</exception>
    public static Layout Read(string folder) {
        string? name = null;
        int? port = null;
        using (var railway = Parse(Path.Combine(folder, "railway.json"))) {
            if (railway.RootElement.ValueKind == JsonValueKind.Object) {
                if (railway.RootElement.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String) name = n.GetString();
                if (railway.RootElement.TryGetProperty("port", out var p) && p.TryGetInt32(out var number)) port = number;
            }
        }
        var connections = new List<LayoutConnection>();
        var file = Path.Combine(folder, "connections.json");
        if (File.Exists(file)) {
            using var doc = Parse(file);
            var items = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement
                : doc.RootElement.TryGetProperty("items", out var i) ? i : default;
            if (items.ValueKind == JsonValueKind.Array) {
                foreach (var item in items.EnumerateArray()) connections.Add(LayoutConnection.From(item));
            }
        }
        return new Layout(folder, name, port, connections);
    }

    private static JsonDocument Parse(string file) {
        try {
            return JsonDocument.Parse(File.ReadAllText(file), Lenient);
        } catch (JsonException ex) {
            throw new InvalidDataException($"{Path.GetFileName(file)} is not readable: {ex.Message}", ex);
        }
    }
}

/// <summary>A connection as the launcher checks it: by serial port, by network address, or a practice railway.</summary>
public sealed record LayoutConnection(string Id, string Plugin, string? SerialPort, string? Host, int? NetworkPort) {
    public bool IsPractice => Plugin.Equals("Simulator", StringComparison.OrdinalIgnoreCase) || Plugin.Contains("Virtual", StringComparison.OrdinalIgnoreCase);

    public static LayoutConnection From(JsonElement item) {
        string? Text(JsonElement e, string key) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        int? Number(JsonElement e, string key) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.TryGetInt32(out var n) ? n : null;
        var settings = item.TryGetProperty("settings", out var s) ? s : default;
        var network = string.Equals(Text(settings, "link"), "Network", StringComparison.OrdinalIgnoreCase);
        return new LayoutConnection(Text(item, "id") ?? "?", Text(item, "plugin") ?? "?",
            network ? null : Text(settings, "port"), network ? Text(settings, "host") : null, network ? Number(settings, "networkPort") : null);
    }
}
