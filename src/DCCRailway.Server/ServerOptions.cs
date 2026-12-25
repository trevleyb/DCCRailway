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

    /// <summary><c>--throttle-port</c>: the throttle port (0: none); null when not given. See <see cref="ThrottleAddressFor"/>.</summary>
    public int? ThrottlePort { get; init; }

    /// <summary><c>--throttle-urls</c>: the throttle port's address in full, winning over everything else; null when not given.</summary>
    public string? ThrottleUrls { get; init; }

    /// <summary>
    /// The throttle port's own token: <c>--throttle-token</c>, else <c>DCC_THROTTLE_TOKEN</c>. Null: the throttle port is open
    /// (a visitor's phone). Never accepted on the main port.
    /// </summary>
    public string? ThrottleToken { get; init; }

    /// <summary>
    /// <c>--decoders</c>: the user's own JMRI decoder folder (<c>xml/decoders</c> of a JMRI install); null when not given, when the
    /// server looks in the usual JMRI install places. Not part of any layout: JMRI's files are the user's, never the app's.
    /// </summary>
    public string? DecodersFolder { get; init; }

    /// <summary>
    /// <c>--stop-on-input-close</c>: the server stops, as on Ctrl-C, when its standard input ends or reads the line <c>stop</c>. The
    /// launcher starts it so: closing the input stops it cleanly on every system (Windows has no signal another program can send
    /// a console program), and a launcher that dies takes the server with it.
    /// </summary>
    public bool StopOnInputClose { get; init; }

    public const int DefaultPort = 80;
    public const string DefaultUrls = "http://0.0.0.0:80";
    public const string TokenVariable = "DCC_TOKEN";
    public const string ThrottleTokenVariable = "DCC_THROTTLE_TOKEN";

    public const string Usage = "usage: dcc-server <config-folder> [--urls <urls>] [--port <n>] [--token <token>] [--web-root <folder>]\n"
                                + "       dcc-server --layouts <folder> [<layout>] [options]\n"
                                + "  --layouts keeps several layouts, each a sub-folder, and starts on <layout>, else the last loaded, else the first;\n"
                                + "  without it the config folder's parent holds the layouts (and its .last-layout), and the server starts on the folder given\n"
                                + "  the address: --urls, else --port <n> (http://0.0.0.0:<n>), else \"port\" in the folder's railway.json, else port 80\n"
                                + "  the throttle port serves only what a driver needs: --throttle-urls <urls>, else --throttle-port <n> (0: none),\n"
                                + "  else the main port plus one (none with --urls); --throttle-token <token> (or DCC_THROTTLE_TOKEN) guards it;\n"
                                + "  it serves the web app's driver page (/drive) from the same --web-root\n"
                                + "  --decoders <folder> is your own JMRI decoder folder (xml/decoders of a JMRI install; default: the usual JMRI places)\n"
                                + "  --stop-on-input-close stops the server when its standard input ends or says \"stop\" (the launcher uses it)";

    // The token is a secret: a record's generated ToString would print it into any log line that formats the options.
    public override string ToString() => $"ServerOptions {{ ConfigFolder = {ConfigFolder}, Urls = {Urls ?? "default"}, Port = {Port?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "default"}, Token = {(Token is null ? "none" : "set")}, WebRoot = {WebRoot ?? "default"}, LayoutsRoot = {LayoutsRoot ?? "none"}, Layout = {Layout ?? "default"}, ThrottlePort = {ThrottlePort?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "default"}, ThrottleUrls = {ThrottleUrls ?? "default"}, ThrottleToken = {(ThrottleToken is null ? "none" : "set")}, DecodersFolder = {DecodersFolder ?? "default"}, StopOnInputClose = {StopOnInputClose} }}";

    /// <summary>The address to listen on, given the config folder's <c>port</c> setting: <c>--urls</c>, else <c>--port</c>, else that port, else port 80.</summary>
    public string AddressFor(int? configPort) =>
        Urls ?? "http://0.0.0.0:" + (Port ?? configPort ?? DefaultPort).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// The throttle port's address, given the config folder's <c>port</c>: <c>--throttle-urls</c>; else <c>--throttle-port</c> (0: none);
    /// else none when <c>--urls</c> was given; else the main port plus one (none above 65535). Null: no throttle port.
    /// </summary>
    public string? ThrottleAddressFor(int? configPort) {
        if (ThrottleUrls is not null) return ThrottleUrls;
        if (ThrottlePort is { } port) return port == 0 ? null : "http://0.0.0.0:" + port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (Urls is not null) return null;
        var next = (Port ?? configPort ?? DefaultPort) + 1;
        return next > 65535 ? null : "http://0.0.0.0:" + next.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Parses the command line; <paramref name="getEnvironment"/> reads an environment variable (a test seam).</summary>
    /// <exception cref="ArgumentException">a missing folder or option value, an unknown option, or more than one folder; the message is the reason.</exception>
    public static ServerOptions Parse(string[] args, Func<string, string?>? getEnvironment = null) {
        ArgumentNullException.ThrowIfNull(args);
        getEnvironment ??= Environment.GetEnvironmentVariable;
        string? folder = null, urls = null, token = null, webRoot = null, layouts = null, throttleUrls = null, throttleToken = null,
                decoders = null;
        int? port = null, throttlePort = null;
        var stopOnInputClose = false;
        for (var i = 0; i < args.Length; i++) {
            var arg = args[i];
            switch (arg) {
                case "--stop-on-input-close":
                    stopOnInputClose = true;
                    break;
                case "--urls":
                case "--port":
                case "--token":
                case "--web-root":
                case "--layouts":
                case "--throttle-port":
                case "--throttle-urls":
                case "--throttle-token":
                case "--decoders":
                    if (i + 1 >= args.Length) throw new ArgumentException($"{arg} needs a value");
                    if (arg == "--throttle-port") throttlePort = ParsePort(args[++i], arg, 0);
                    else if (arg == "--throttle-urls") throttleUrls = args[++i];
                    else if (arg == "--throttle-token") throttleToken = args[++i];
                    else if (arg == "--decoders") decoders = args[++i];
                    else if (arg == "--urls") urls = args[++i];
                    else if (arg == "--layouts") layouts = args[++i];
                    else if (arg == "--port") port = ParsePort(args[++i], arg, 1);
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
        throttleToken = string.IsNullOrEmpty(throttleToken) ? getEnvironment(ThrottleTokenVariable) : throttleToken;
        return new ServerOptions(layouts is null ? folder! : "", string.IsNullOrWhiteSpace(urls) ? null : urls, string.IsNullOrEmpty(token) ? null : token,
            string.IsNullOrWhiteSpace(webRoot) ? null : webRoot, port) {
            LayoutsRoot = layouts, Layout = layouts is null ? null : folder, ThrottlePort = throttlePort,
            ThrottleUrls = string.IsNullOrWhiteSpace(throttleUrls) ? null : throttleUrls, ThrottleToken = string.IsNullOrEmpty(throttleToken) ? null : throttleToken,
            DecodersFolder = string.IsNullOrWhiteSpace(decoders) ? null : decoders, StopOnInputClose = stopOnInputClose
        };
    }

    /// <summary>
    /// These options with <see cref="ConfigFolder"/> set: unchanged without <see cref="LayoutsRoot"/>, or once set; else the full
    /// path of <see cref="Layout"/> under the root, else of the layout loaded last, else of the first by name.
    /// </summary>
    /// <exception cref="ArgumentException">there is no such layout, or none at all.</exception>
    public ServerOptions Resolve() {
        if (LayoutsRoot is null) return WithParentAsRoot();
        if (ConfigFolder.Length > 0) return this;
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

    /// <summary>
    /// Without <c>--layouts</c> (R4b, spec §4b): the given folder's parent holds the layout sets, so its sibling layouts can be
    /// switched to; the server still starts on the folder given. A folder whose name is not a usable layout name, or with no
    /// parent on disk, keeps one layout as before.
    /// </summary>
    private ServerOptions WithParentAsRoot() {
        var full = Path.GetFullPath(ConfigFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var parent = Path.GetDirectoryName(full);
        var name = Path.GetFileName(full);
        if (parent is null || name.Length == 0 || Service.Config.LayoutFolders.NameProblem(name) is not null || !Directory.Exists(parent)) return this;
        // A single config file, or a folder that does not look like a layout yet, would not be in its parent's list: keep one.
        if (!Directory.Exists(full) || !Service.Config.LayoutFolders.IsLayout(full)) return this;
        return this with { LayoutsRoot = parent, Layout = name };
    }

    private static int ParsePort(string value, string option, int lowest) =>
        int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var port) && port >= lowest && port <= 65535
            ? port
            : throw new ArgumentException($"{option} must be a number from {lowest} to 65535, got '{value}'");
}
