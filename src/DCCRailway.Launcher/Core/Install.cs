namespace DCCRailway.Launcher.Core;

/// <summary>
/// Where the programs the launcher runs are: <c>dcc-server</c>, the web app it serves, and the <c>dcc</c> prompt (for the layout
/// check). In a package they sit beside the launcher (<c>dcc-server/</c>, with <c>wwwroot</c> inside it, and <c>dcc/</c>), or in a Mac
/// app's <c>Contents/Resources</c>. In this source tree they are the build outputs, and <see cref="Repo"/> is set, so the launcher
/// can build what is missing or older than its source.
/// </summary>
public sealed record Install(string? Server, string? WebRoot, string? Cli, string? Repo) {
    public static string Exe(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;

    /// <summary>Finds the programs: the settings' own first, then beside the launcher, then in a source tree above it or the current folder.</summary>
    public static Install Find(LauncherSettings settings, string launcherFolder, string currentFolder) {
        var packaged = new[] { launcherFolder, Path.Combine(launcherFolder, ".."), Path.Combine(launcherFolder, "..", "Resources") }.Select(Path.GetFullPath).ToList();
        var packagedServer = packaged.Select(f => Path.Combine(f, "dcc-server", Exe("dcc-server"))).FirstOrDefault(File.Exists);
        // A package carries its own programs: a source tree around it (a package built into dist/) is not what it runs.
        var repo = packagedServer is not null ? null : RepoAbove(launcherFolder) ?? RepoAbove(currentFolder);

        var server = settings.Server is { Length: > 0 } s ? s : packagedServer ?? (repo is null ? null : Newest(repo, "DCCRailway.Server", "dcc-server"));
        var webRoot = settings.WebRoot is { Length: > 0 } w ? w
            : server is not null && HasWebApp(Path.Combine(Path.GetDirectoryName(server)!, "wwwroot")) ? Path.Combine(Path.GetDirectoryName(server)!, "wwwroot")
            : repo is not null && HasWebApp(Path.Combine(repo, "publish", "web", "wwwroot")) ? Path.Combine(repo, "publish", "web", "wwwroot")
            : null;
        var cli = packaged.Select(f => Path.Combine(f, "dcc", Exe("dcc"))).FirstOrDefault(File.Exists)
                  ?? (repo is null ? null : Newest(repo, "DCCRailway.Cli", "dcc"));
        return new Install(server, webRoot is null ? null : Path.GetFullPath(webRoot), cli, repo);
    }

    /// <summary>Whether the folder holds a published web app (its <c>index.html</c> and <c>_framework</c>).</summary>
    public static bool HasWebApp(string folder) => File.Exists(Path.Combine(folder, "index.html")) && Directory.Exists(Path.Combine(folder, "_framework"));

    /// <summary>The folder holding <c>DCCRailway.sln</c>, at or above <paramref name="from"/>; null when there is none.</summary>
    public static string? RepoAbove(string from) {
        for (var dir = new DirectoryInfo(Path.GetFullPath(from)); dir is not null; dir = dir.Parent) {
            if (File.Exists(Path.Combine(dir.FullName, "DCCRailway.sln"))) return dir.FullName;
        }
        return null;
    }

    /// <summary>The newer of a project's Debug and Release builds of the program; null when neither has been built.</summary>
    private static string? Newest(string repo, string project, string program) =>
        new[] { "Debug", "Release" }.Select(c => Path.Combine(repo, "src", project, "bin", c, "net11.0", Exe(program)))
                                    .Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();

    /// <summary>In a source tree: whether the server was built before its source last changed (the web app's projects aside).</summary>
    public bool ServerIsOlderThanSource() {
        if (Repo is null || Server is null || !File.Exists(Server)) return false;
        var built = File.GetLastWriteTimeUtc(Path.ChangeExtension(Server, null) + ".dll") is var dll && dll.Year > 1601 ? dll : File.GetLastWriteTimeUtc(Server);
        return NewestSource(Path.Combine(Repo, "src"), ServerSource) > built;
    }

    /// <summary>The projects the server is built from: all but the web app's, the plugins' screens and the launcher.</summary>
    private static bool ServerSource(string name) =>
        name is not ("DCCRailway.Web" or "DCCRailway.Web.Wasm" or "DCCRailway.Launcher") && !name.EndsWith(".Web", StringComparison.Ordinal);

    /// <summary>The projects the web app is built from: its own, the plugins' screens and settings, the API and the client.</summary>
    private static bool WebSource(string name) =>
        name is "DCCRailway.Web" or "DCCRailway.Web.Wasm" or "DCCRailway.Api" or "DCCRailway.Client"
        || name.EndsWith(".Web", StringComparison.Ordinal) || name.EndsWith(".Api", StringComparison.Ordinal);

    /// <summary>In a source tree: whether the web app was published before its source (or a plugin's screens) last changed.</summary>
    public bool WebAppIsOlderThanSource() {
        if (Repo is null || WebRoot is null || !WebRoot.StartsWith(Path.Combine(Repo, "publish"), StringComparison.Ordinal)) return false;
        var framework = Path.Combine(WebRoot, "_framework");
        if (!Directory.Exists(framework)) return false;
        var published = Directory.EnumerateFiles(framework).Select(File.GetLastWriteTimeUtc).DefaultIfEmpty(DateTime.MinValue).Max();
        return NewestSource(Path.Combine(Repo, "src"), WebSource) > published;
    }

    /// <summary>The newest change to source (code, pages, styles, scripts, projects) in the projects <paramref name="take"/> picks.</summary>
    private static DateTime NewestSource(string src, Func<string, bool> take) {
        if (!Directory.Exists(src)) return DateTime.MinValue;
        var newest = DateTime.MinValue;
        foreach (var project in Directory.EnumerateDirectories(src).Where(d => take(Path.GetFileName(d)))) {
            foreach (var file in Directory.EnumerateFiles(project, "*", SearchOption.AllDirectories)) {
                var relative = Path.GetRelativePath(project, file);
                if (relative.StartsWith("bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal) || relative.StartsWith("obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)) continue;
                if (Path.GetExtension(file) is not (".cs" or ".razor" or ".css" or ".js" or ".csproj" or ".html" or ".json")) continue;
                var at = File.GetLastWriteTimeUtc(file);
                if (at > newest) newest = at;
            }
        }
        return newest;
    }
}
