using System.IO.Compression;

namespace DCCRailway.Service.Config;

/// <summary>A layout's config as a zip, for a backup: every file of the folder, or the one file of a single-file config.</summary>
public static class ConfigExport {
    /// <summary>
    /// The zip of <paramref name="path"/>: a folder's files with their relative paths (separated by <c>/</c>), leaving out a save's
    /// commit manifest and temp files; or a single file. Run it while holding the store (<c>ConfigStore.ExclusiveAsync</c>), so no
    /// save is half done.
    /// </summary>
    public static byte[] Zip(string path) {
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true)) {
            if (Directory.Exists(path)) {
                foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)) {
                    var name = Path.GetFileName(file);
                    if (name == FolderWriter.ManifestName || FolderWriter.TempName().IsMatch(name)) continue;
                    zip.CreateEntryFromFile(file, Path.GetRelativePath(path, file).Replace(Path.DirectorySeparatorChar, '/'), CompressionLevel.Optimal);
                }
            } else {
                zip.CreateEntryFromFile(path, Path.GetFileName(path), CompressionLevel.Optimal);
            }
        }
        return bytes.ToArray();
    }

    /// <summary>The backup's file name: the folder's name (or the file's, without its extension), then the time as <c>yyyyMMdd-HHmm</c>.</summary>
    public static string FileName(string path, DateTime now) {
        var trimmed = Path.TrimEndingDirectorySeparator(path);
        var stem = Directory.Exists(trimmed) ? Path.GetFileName(trimmed) : Path.GetFileNameWithoutExtension(trimmed);
        return $"{stem}-{now:yyyyMMdd-HHmm}.zip";
    }
}
