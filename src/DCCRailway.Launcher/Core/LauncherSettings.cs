using System.Text.Json;
using System.Text.Json.Serialization;

namespace DCCRailway.Launcher.Core;

/// <summary>
/// What the launcher runs: kept in <c>launcher.json</c> in the user's settings folder (<see cref="SettingsFile.DefaultPath"/>),
/// edited on the launcher's Settings tab or by hand. Only the layout is needed; the rest is found or has a default.
/// </summary>
public sealed record LauncherSettings {
    /// <summary>The layout folder the server runs (the one holding <c>railway.json</c>).</summary>
    public string? Layout { get; init; }

    /// <summary>The folder holding the layouts offered on Status (each a folder with <c>railway.json</c>); null: the one holding
    /// <see cref="Layout"/>, else <c>railways</c> in the home folder.</summary>
    public string? Layouts { get; init; }

    /// <summary>The port; null: the layout's <c>railway.json</c> <c>port</c>, else 8080.</summary>
    public int? Port { get; init; }

    /// <summary>Open the web app in the browser once the server answers.</summary>
    public bool OpenBrowser { get; init; } = true;

    /// <summary>Start the server as soon as the launcher opens (when every check passes).</summary>
    public bool StartWithLauncher { get; init; }

    /// <summary>
    /// The token the web app and the <c>dcc</c> prompt must give. Null: never set, so the launcher makes one the first time;
    /// empty: none, chosen on purpose, and the server is open to anyone on the network. Handed to
    /// the server in its environment (<c>DCC_TOKEN</c>), never on its command line, where other programs could read it.
    /// </summary>
    public string? Token { get; init; }

    /// <summary>The <c>dcc-server</c> program; null: found next to the launcher, or in this source tree.</summary>
    public string? Server { get; init; }

    /// <summary>The web app's <c>wwwroot</c> folder; null: found beside the server, or in this source tree.</summary>
    public string? WebRoot { get; init; }

    /// <summary>The user's own JMRI decoder folder, passed as <c>--decoders</c>; null: the server looks in the usual places.</summary>
    public string? Decoders { get; init; }
}

/// <summary>Reading and writing <c>launcher.json</c>.</summary>
public static class SettingsFile {
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) {
        WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true
    };

    /// <summary>
    /// Where the settings are kept: <c>~/Library/Application Support/DCCRailway</c> on a Mac, <c>%APPDATA%\DCCRailway</c> on
    /// Windows, <c>$XDG_CONFIG_HOME/DCCRailway</c> (else <c>~/.config/DCCRailway</c>) elsewhere. <c>DCC_LAUNCHER_SETTINGS</c> names
    /// another file.
    /// </summary>
    public static string DefaultPath {
        get {
            if (Environment.GetEnvironmentVariable("DCC_LAUNCHER_SETTINGS") is { Length: > 0 } other) return other;
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var folder = OperatingSystem.IsMacOS() ? Path.Combine(home, "Library", "Application Support")
                : OperatingSystem.IsWindows() ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
                : Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } xdg ? xdg : Path.Combine(home, ".config");
            return Path.Combine(folder, "DCCRailway", "launcher.json");
        }
    }

    /// <summary>The settings in the file; the defaults when there is none. A file that cannot be read is reported, not replaced.</summary>
    /// <exception cref="InvalidDataException">the file is not readable as settings; the message says why.</exception>
    public static LauncherSettings Load(string path) {
        if (!File.Exists(path)) return new LauncherSettings();
        try {
            return JsonSerializer.Deserialize<LauncherSettings>(File.ReadAllText(path), Json) ?? new LauncherSettings();
        } catch (JsonException ex) {
            throw new InvalidDataException($"{path} is not readable: {ex.Message}", ex);
        }
    }

    /// <summary>Writes the settings, making the folder if need be; written to a new file first, so a failed write loses nothing.</summary>
    public static void Save(string path, LauncherSettings settings) {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".new";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, Json));
        File.Move(temp, path, overwrite: true);
    }
}
