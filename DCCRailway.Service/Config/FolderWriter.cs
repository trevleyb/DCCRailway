using System.Text.Json;
using System.Text.RegularExpressions;

namespace DCCRailway.Service.Config;

/// <summary>The file-system steps of a save, as a seam so a test can fail after step N. Paths are absolute.</summary>
internal interface IFileSystemSteps {
    void WriteTemp(string path, string content);
    void WriteManifest(string path, string content);
    void Rename(string from, string to);
    void DeleteManifest(string path);
}

/// <summary>
/// Saves several files of a config folder all-or-nothing: temp files, then a <c>.commit</c> manifest (the commit point),
/// then the renames, then the manifest is deleted. <see cref="Recover"/> finishes a committed save, or discards an
/// uncommitted one, so a load sees exactly the old files or exactly the new ones.
/// </summary>
internal sealed partial class FolderWriter(string folder, IFileSystemSteps? steps = null) {
    internal const string ManifestName = ".commit";

    private readonly string _folder = Path.GetFullPath(folder);
    private readonly IFileSystemSteps _steps = steps ?? new DiskSteps();

    private sealed record Rename(string From, string To);

    private sealed record Manifest(IReadOnlyList<Rename>? Renames = null);

    [GeneratedRegex(@"\.tmp-[0-9a-f]{32}$")]
    private static partial Regex TempName();

    /// <summary>
    /// Writes <paramref name="files"/> (path relative to the folder, such as <c>locos.json</c> or <c>rules/demo.rules</c> → content).
    /// An exception leaves the folder for <see cref="Recover"/>; nothing is cleaned up here, as after a crash.
    /// </summary>
    public void Commit(IReadOnlyDictionary<string, string> files) {
        ArgumentNullException.ThrowIfNull(files);
        var renames = new List<Rename>();
        foreach (var (name, content) in files) {
            var to = Normalise(name);
            var from = $"{to}.tmp-{Guid.NewGuid():N}";
            var dir = Path.GetDirectoryName(Absolute(to));
            if (dir is not null) Directory.CreateDirectory(dir);
            _steps.WriteTemp(Absolute(from), content);
            renames.Add(new Rename(from, to));
        }

        _steps.WriteManifest(Path.Combine(_folder, ManifestName), JsonSerializer.Serialize(new Manifest(renames), ManifestOptions));
        foreach (var r in renames) _steps.Rename(Absolute(r.From), Absolute(r.To));
        _steps.DeleteManifest(Path.Combine(_folder, ManifestName));
    }

    /// <summary>
    /// Finishes the renames of a leftover manifest (skipping any whose source is gone), deletes the manifest, then deletes
    /// orphan temp files. A manifest that is not valid JSON was torn before the commit point: it is discarded with the temp files.
    /// </summary>
    public static void Recover(string folder) {
        var full = Path.GetFullPath(folder);
        if (!Directory.Exists(full)) return;

        var manifest = Path.Combine(full, ManifestName);
        if (File.Exists(manifest)) {
            var renames = TryReadManifest(manifest);
            foreach (var r in renames) {
                var from = Path.GetFullPath(Path.Combine(full, r.From));
                var to = Path.GetFullPath(Path.Combine(full, r.To));
                if (!Inside(full, from) || !Inside(full, to) || !File.Exists(from)) continue;
                File.Move(from, to, overwrite: true);
            }
            File.Delete(manifest);
        }

        foreach (var dir in new[] { full, Path.Combine(full, ConfigKinds.RulesFolder) }) {
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.GetFiles(dir, "*.tmp-*").Where(f => TempName().IsMatch(f))) File.Delete(file);
        }
    }

    private static readonly JsonSerializerOptions ManifestOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private static IReadOnlyList<Rename> TryReadManifest(string path) {
        try {
            return JsonSerializer.Deserialize<Manifest>(File.ReadAllText(path), ManifestOptions)?.Renames ?? [];
        } catch (JsonException) {
            return [];
        }
    }

    private static bool Inside(string root, string path) =>
        path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    private string Absolute(string relative) => Path.Combine(_folder, relative);

    private string Normalise(string name) {
        var relative = name.Replace('\\', '/');
        if (!Inside(_folder, Path.GetFullPath(Absolute(relative)))) throw new ArgumentException($"'{name}' is outside the config folder.", nameof(name));
        return relative;
    }
}

/// <summary>Each write is flushed to disk before the next step.</summary>
internal sealed class DiskSteps : IFileSystemSteps {
    public void WriteTemp(string path, string content) => WriteFlushed(path, content);

    public void WriteManifest(string path, string content) => WriteFlushed(path, content);

    public void Rename(string from, string to) => File.Move(from, to, overwrite: true);

    public void DeleteManifest(string path) => File.Delete(path);

    private static void WriteFlushed(string path, string content) {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using (var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false), leaveOpen: true)) writer.Write(content);
        stream.Flush(true);
    }
}
