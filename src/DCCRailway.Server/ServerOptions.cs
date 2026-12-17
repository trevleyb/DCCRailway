namespace DCCRailway.Server;

/// <summary>
/// What <c>dcc-server &lt;config-folder&gt; [--urls &lt;u&gt;] [--port &lt;n&gt;] [--token &lt;t&gt;]</c> runs with. The token comes from
/// <c>--token</c>, else the <c>DCC_TOKEN</c> environment variable, and is never read from or written to the config folder. Null: no
/// token, everything open. The address: <c>--urls</c> (null when not given) wins, then <c>--port</c>, then the folder's
/// <c>railway.json</c> <c>port</c>, then <see cref="DefaultUrls"/> (see <see cref="AddressFor"/>).
/// </summary>
/// <remarks>
/// With <c>--layouts &lt;root&gt;</c> the server keeps several layouts under the root and can switch between them; the folder it
/// starts on is then the optional positional argument, a layout's folder name (<see cref="Layout"/>), and <see cref="ConfigFolder"/>
/// is "" until <see cref="Resolve"/> picks it.
/// </remarks>
public sealed record ServerOptions(string ConfigFolder, string? Urls, string? Token, string? WebRoot = null, int? Port = null) {
    /// <summary>The folder holding the layouts (<c>--layouts</c>); null: one layout, <see cref="ConfigFolder"/>.</summary>
    public string? LayoutsRoot { get; init; }

    /// <summary>With <see cref="LayoutsRoot"/>: the layout to start on, as given (null: the last loaded, else the first by name).</summary>
    public string? Layout { get; init; }

    public const int DefaultPort = 80;
    public const string DefaultUrls = "http://0.0.0.0:80";
    public const string TokenVariable = "DCC_TOKEN";

    public const string Usage = "usage: dcc-server <config-folder> [--urls <urls>] [--port <n>] [--token <token>] [--web-root <folder>]\n"
                                + "       dcc-server --layouts <folder> [<layout>] [options]\n"
                                + "  --layouts keeps several layouts, each a sub-folder, and starts on <layout>, else the last loaded, else the first\n"
                                + "  the address: --urls, else --port <n> (http://0.0.0.0:<n>), else \"port\" in the folder's railway.json, else port 80";

    // The token is a secret: a record's generated ToString would print it into any log line that formats the options.
    public override string ToString() => $"ServerOptions {{ ConfigFolder = {ConfigFolder}, Urls = {Urls ?? "default"}, Port = {Port?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "default"}, Token = {(Token is null ? "none" : "set")}, WebRoot = {WebRoot ?? "default"}, LayoutsRoot = {LayoutsRoot ?? "none"}, Layout = {Layout ?? "default"} }}";

    /// <summary>The address to listen on, given the config folder's <c>port</c> setting: <c>--urls</c>, else <c>--port</c>, else that port, else port 80.</summary>
    public string AddressFor(int? configPort) =>
        Urls ?? "http://0.0.0.0:" + (Port ?? configPort ?? DefaultPort).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Parses the command line; <paramref name="getEnvironment"/> reads an environment variable (a test seam).</summary>
    /// <exception cref="ArgumentException">a missing folder or option value, an unknown option, or more than one folder; the message is the reason.</exception>
    public static ServerOptions Parse(string[] args, Func<string, string?>? getEnvironment = null) {
        ArgumentNullException.ThrowIfNull(args);
        getEnvironment ??= Environment.GetEnvironmentVariable;
        string? folder = null, urls = null, token = null, webRoot = null, layouts = null;
        int? port = null;
        for (var i = 0; i < args.Length; i++) {
            var arg = args[i];
            switch (arg) {
                case "--urls":
                case "--port":
                case "--token":
                case "--web-root":
                case "--layouts":
                    if (i + 1 >= args.Length) throw new ArgumentException($"{arg} needs a value");
                    if (arg == "--urls") urls = args[++i];
                    else if (arg == "--layouts") layouts = args[++i];
                    else if (arg == "--port") port = ParsePort(args[++i]);
                    else if (arg == "--token") token = args[++i];
                    else webRoot = args[++i];
                    break;
                default:
                    if (arg.StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException($"unknown option {arg}");
                    if (folder is not null) throw new ArgumentException($"unexpected argument '{arg}'");
                    folder = arg;
                    break;
            }
        }
        if (layouts is not null) {
            if (string.IsNullOrWhiteSpace(layouts)) throw new ArgumentException("--layouts needs a folder");
            if (folder is not null && Service.Config.LayoutFolders.NameProblem(folder) is { } problem) throw new ArgumentException($"the layout '{folder}': {problem}");
        } else if (string.IsNullOrWhiteSpace(folder)) {
            throw new ArgumentException("the config folder is missing");
        }
        token = string.IsNullOrEmpty(token) ? getEnvironment(TokenVariable) : token;
        return new ServerOptions(layouts is null ? folder! : "", string.IsNullOrWhiteSpace(urls) ? null : urls, string.IsNullOrEmpty(token) ? null : token,
            string.IsNullOrWhiteSpace(webRoot) ? null : webRoot, port) { LayoutsRoot = layouts, Layout = layouts is null ? null : folder };
    }

    /// <summary>
    /// These options with <see cref="ConfigFolder"/> set: unchanged without <see cref="LayoutsRoot"/>, or once set; else the full
    /// path of <see cref="Layout"/> under the root, else of the layout loaded last, else of the first by name.
    /// </summary>
    /// <exception cref="ArgumentException">there is no such layout, or none at all.</exception>
    public ServerOptions Resolve() {
        if (LayoutsRoot is null || ConfigFolder.Length > 0) return this;
        var folders = new Service.Config.LayoutFolders(LayoutsRoot);
        string name;
        if (Layout is not null) {
            name = folders.Find(Layout) ?? throw new ArgumentException($"There is no layout '{Layout}' in {folders.Root}");
        } else {
            name = folders.LastLoaded() ?? folders.Names().FirstOrDefault()
                   ?? throw new ArgumentException($"there are no layouts in {folders.Root}: make a sub-folder holding a railway.json");
        }
        return this with { ConfigFolder = folders.PathOf(name), Layout = name };
    }

    private static int ParsePort(string value) =>
        int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var port) && port is >= 1 and <= 65535
            ? port
            : throw new ArgumentException($"--port must be a number from 1 to 65535, got '{value}'");
}
