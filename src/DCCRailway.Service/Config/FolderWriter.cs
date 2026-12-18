using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace DCCRailway.Service.Config;

/// <summary>The file-system steps of a save, as a seam so a test can fail after step N. Paths are absolute.</summary>
internal interface IFileSystemSteps {
    void WriteTemp(string path, string content);
    void WriteManifest(string path, string content);
    void Rename(string from, string to);
    void DeleteFile(string path);
    void DeleteManifest(string path);
}

/// <summary>
/// The manifest is durable (the save is committed) but finishing it failed, and so did the retry. The new config is
/// committed and the next load will complete it: callers must adopt the new config, not roll back.
/// </summary>
internal sealed class CommitIncompleteException(string message, Exception inner) : IOException(message, inner);

/// <summary>
/// Saves several files of a config folder all-or-nothing: temp files, then a <c>.commit</c> manifest (the commit point),
/// then the renames and deletes, then the manifest is deleted. <see cref="Recover"/> finishes a committed save, or discards
/// an uncommitted one, so a load sees exactly the old files or exactly the new ones.
/// Directories are not fsynced: file contents are flushed, which is what the commit point relies on; a lost directory
/// entry after power loss would need the whole folder to be inconsistent in a way no portable .NET call can prevent.
/// </summary>
internal sealed partial class FolderWriter(string folder, IFileSystemSteps? steps = null) {
    internal const string ManifestName = ".commit";

    private readonly string _folder = Path.GetFullPath(folder);
    private readonly IFileSystemSteps _steps = steps ?? new DiskSteps();

    /// <summary>A rename (<c>From</c> and <c>To</c>), or a delete (<c>To</c> only). Paths are relative to the folder.</summary>
    private sealed record Entry(string? From, string To);

    private sealed record Manifest(IReadOnlyList<Entry>? Renames = null);

    /// <summary>A temp file a save writes before its commit point (also skipped by the config export).</summary>
    [GeneratedRegex(@"\.tmp-[0-9a-f]{32}$")]
    internal static partial Regex TempName();

    /// <summary>
    /// Runs <see cref="Recover"/> first, so a stale commit is completed before this one applies. Then writes
    /// <paramref name="writes"/> (path relative to the folder, such as <c>locos.json</c> or <c>rules/demo.rules</c> → content)
    /// and removes <paramref name="deletes"/> (a missing file is a no-op). A delete that names the same file as a write (the
    /// same name, or one the disk takes for it: another case or Unicode normalisation) is dropped: it would delete what was
    /// just written.
    /// An exception before the commit point leaves the folder exactly as it was (own temp files removed). Once the commit
    /// point is passed, a failure is retried through recovery; if that fails too, <see cref="CommitIncompleteException"/>.
    /// </summary>
    /// <exception cref="CommitIncompleteException">committed but not finished; the next load completes it.</exception>
    public void Commit(IReadOnlyDictionary<string, string> writes, IReadOnlyCollection<string>? deletes = null) {
        ArgumentNullException.ThrowIfNull(writes);
        RecoverCore();

        var kept = (deletes ?? []).Where(d => !writes.Keys.Any(w => SameFile(Normalise(w), Normalise(d)))).ToList();
        var entries = new List<Entry>();
        var manifestPath = Path.Combine(_folder, ManifestName);
        try {
            foreach (var (name, content) in writes) {
                var to = Normalise(name);
                var from = $"{to}.tmp-{Guid.NewGuid():N}";
                var dir = Path.GetDirectoryName(Absolute(to));
                if (dir is not null) Directory.CreateDirectory(dir);
                entries.Add(new Entry(from, to));
                _steps.WriteTemp(Absolute(from), content);
            }
            foreach (var name in kept) entries.Add(new Entry(null, Normalise(name)));
            _steps.WriteManifest(manifestPath, JsonSerializer.Serialize(new Manifest(entries), ManifestOptions));
        } catch {
            foreach (var e in entries) if (e.From is not null) TryDelete(Absolute(e.From));
            TryDelete(manifestPath);
            throw;
        }

        try {
            Apply(entries);
        } catch (Exception first) {
            try {
                RecoverCore();
            } catch (Exception second) {
                throw new CommitIncompleteException(
                    "the new config is committed but could not be completed; it will be completed on the next load.", new AggregateException(first, second));
            }
        }
    }

    /// <summary>
    /// Finishes the renames and deletes of a leftover manifest (skipping any rename whose source is gone), deletes the
    /// manifest, then deletes orphan temp files. A manifest that is not valid JSON was torn before the commit point: it is
    /// discarded with the temp files. This changes the folder: do not run it while a <see cref="Commit"/> is in progress on the same folder.
    /// </summary>
    public static void Recover(string folder) => new FolderWriter(folder).RecoverCore();

    /// <summary>
    /// Finishes this folder's earlier save if it was committed but left incomplete (<see cref="CommitIncompleteException"/>);
    /// otherwise changes nothing. Throws if it still can't be finished.
    /// </summary>
    public void FinishPending() {
        if (File.Exists(Path.Combine(_folder, ManifestName))) RecoverCore();
    }

    private void RecoverCore() {
        if (!Directory.Exists(_folder)) return;

        var manifest = Path.Combine(_folder, ManifestName);
        if (File.Exists(manifest)) Apply(TryReadManifest(manifest));

        foreach (var dir in new[] { _folder, Path.Combine(_folder, ConfigKinds.RulesFolder), Path.Combine(_folder, ConfigKinds.PanelsFolder) }) {
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.GetFiles(dir, "*.tmp-*").Where(f => TempName().IsMatch(f))) File.Delete(file);
        }
    }

    /// <summary>Renames first, then deletes, then removes the manifest. Safe to repeat after a partial run.</summary>
    private void Apply(IReadOnlyList<Entry> entries) {
        foreach (var e in entries.Where(e => e.From is not null)) {
            var from = Path.GetFullPath(Absolute(e.From!));
            var to = Path.GetFullPath(Absolute(e.To));
            if (!Inside(_folder, from) || !Inside(_folder, to) || !File.Exists(from)) continue;
            _steps.Rename(from, to);
        }
        foreach (var e in entries.Where(e => e.From is null)) {
            var path = Path.GetFullPath(Absolute(e.To));
            if (Inside(_folder, path) && File.Exists(path)) _steps.DeleteFile(path);
        }
        _steps.DeleteManifest(Path.Combine(_folder, ManifestName));
    }

    /// <summary>
    /// True when <paramref name="a"/> and <paramref name="b"/> name one file, as the disk decides it: the same name, or two
    /// names that both open in one folder that doesn't list both. A disk may ignore case, Unicode normalisation (APFS) or
    /// both; one that keeps two names apart lists both.
    /// </summary>
    private bool SameFile(string a, string b) {
        if (a == b) return true;
        var dir = Path.GetDirectoryName(Absolute(a))!;
        if (dir != Path.GetDirectoryName(Absolute(b))) return false;
        if (!File.Exists(Absolute(a)) || !File.Exists(Absolute(b))) return false;
        var listed = Directory.GetFiles(dir).Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);
        return !(listed.Contains(Path.GetFileName(a)) && listed.Contains(Path.GetFileName(b)));
    }

    private static readonly JsonSerializerOptions ManifestOptions = new(JsonSerializerDefaults.Web) {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static IReadOnlyList<Entry> TryReadManifest(string path) {
        try {
            return JsonSerializer.Deserialize<Manifest>(File.ReadAllText(path), ManifestOptions)?.Renames ?? [];
        } catch (JsonException) {
            return [];
        }
    }

    private static void TryDelete(string path) {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static bool Inside(string root, string path) =>
        path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    private string Absolute(string relative) => Path.Combine(_folder, relative);

    /// <summary>Only the folder root, <c>rules/</c> and <c>panels/</c> (the places <see cref="Recover"/> scans) are allowed.</summary>
    private static string Normalise(string name) {
        var relative = name.Replace('\\', '/');
        var parts = relative.Split('/');
        var ok = parts.Length switch {
            1 => true,
            2 => parts[0] is ConfigKinds.RulesFolder or ConfigKinds.PanelsFolder,
            _ => false,
        };
        if (!ok || parts.Any(p => p is "" or "." or "..") || parts[^1] == ManifestName || TempName().IsMatch(parts[^1])) {
            throw new ArgumentException($"'{name}' is not a file in the config folder or its rules or panels folder.", nameof(name));
        }
        return relative;
    }
}

/// <summary>Each write is flushed to disk before the next step.</summary>
internal sealed class DiskSteps : IFileSystemSteps {
    public void WriteTemp(string path, string content) => WriteFlushed(path, content);

    public void WriteManifest(string path, string content) => WriteFlushed(path, content);

    public void Rename(string from, string to) => File.Move(from, to, overwrite: true);

    public void DeleteFile(string path) => File.Delete(path);

    public void DeleteManifest(string path) => File.Delete(path);

    private static void WriteFlushed(string path, string content) {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using (var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false), leaveOpen: true)) writer.Write(content);
        stream.Flush(true);
    }
}
