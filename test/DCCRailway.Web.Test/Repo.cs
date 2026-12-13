using System.Text.Json;

namespace DCCRailway.Web.Test;

/// <summary>Files of the repository the tests read: the web projects' sources and their restored dependency graphs.</summary>
internal static class Repo {
    /// <summary>The folder holding DCCRailway.sln, found by walking up from the test output folder.</summary>
    public static string Root { get; } = FindRoot();

    public static string WebRoot => Path.Combine(Root, "src", "DCCRailway.Web", "wwwroot");
    public static string FasciaCss => Path.Combine(WebRoot, "css", "fascia.css");
    public static string IndexHtml => Path.Combine(Root, "src", "DCCRailway.Web.Wasm", "wwwroot", "index.html");

    /// <summary>The restore graph (obj/project.assets.json) of a project under src/.</summary>
    public static JsonDocument Assets(string project) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "src", project, "obj", "project.assets.json")));

    /// <summary>The names of every package and project in a project's resolved dependency closure.</summary>
    public static IReadOnlyList<string> Closure(string project) {
        using var assets = Assets(project);
        return assets.RootElement.GetProperty("libraries").EnumerateObject().Select(l => l.Name.Split('/')[0]).ToList();
    }

    /// <summary>A file inside a restored package, as the project restored it (e.g. Radzen's material-base.css).</summary>
    public static string PackageFile(string project, string package, string relative) {
        using var assets = Assets(project);
        var root = assets.RootElement;
        var library = root.GetProperty("libraries").EnumerateObject()
            .Single(l => l.Name.StartsWith(package + "/", StringComparison.OrdinalIgnoreCase));
        var folder = root.GetProperty("packageFolders").EnumerateObject().First().Name;
        return Path.Combine(folder, library.Value.GetProperty("path").GetString()!, relative);
    }

    private static string FindRoot() {
        for (var dir = new DirectoryInfo(NUnit.Framework.TestContext.CurrentContext.TestDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "DCCRailway.sln"))) return dir.FullName;
        throw new InvalidOperationException("DCCRailway.sln not found above the test folder");
    }
}
