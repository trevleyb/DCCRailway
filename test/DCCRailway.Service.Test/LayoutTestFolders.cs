namespace DCCRailway.Service.Test;

/// <summary>
/// A temp root holding simulator layouts for the layout tests. Layout A: turnouts t1..t3 at 11..13, loco gp9 at 3204, route r1
/// over all three, a step of 300 ms. Layout B: turnout t1 at 22.
/// </summary>
internal sealed class LayoutTestFolders : IDisposable {
    public string Root { get; } = Directory.CreateTempSubdirectory("dcc-layouts-").FullName;

    public string PathOf(string name) => Path.Combine(Root, name);

    public static LayoutTestFolders WithAandB() {
        var f = new LayoutTestFolders();
        f.Write("A", "railway.json", """{ "version": 1, "name": "Layout A", "routeStepMs": 300 }""");
        f.Write("A", "connections.json", Items("""{ "id": "sim", "plugin": "Simulator" }"""));
        f.Write("A", "turnouts.json", Items("""{ "id": "t1", "connection": "sim", "address": 11 }""",
            """{ "id": "t2", "connection": "sim", "address": 12 }""", """{ "id": "t3", "connection": "sim", "address": 13 }"""));
        f.Write("A", "locos.json", Items("""{ "id": "gp9", "address": 3204, "long": true, "connection": "sim" }"""));
        f.Write("A", "routes.json", Items("""
            { "id": "r1", "turnouts": [ { "turnout": "t1", "position": "thrown" }, { "turnout": "t2", "position": "thrown" },
              { "turnout": "t3", "position": "thrown" } ] }
            """));
        f.Write("B", "railway.json", """{ "version": 1, "name": "Layout B" }""");
        f.Write("B", "connections.json", Items("""{ "id": "sim", "plugin": "Simulator" }"""));
        f.Write("B", "turnouts.json", Items("""{ "id": "t1", "connection": "sim", "address": 22 }"""));
        return f;
    }

    public static string Items(params string[] items) => $$"""{ "version": 1, "items": [ {{string.Join(", ", items)}} ] }""";

    public void Write(string layout, string file, string text) {
        var path = Path.Combine(Root, layout, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    public void Dispose() {
        if (Directory.Exists(Root)) Directory.Delete(Root, true);
    }
}
