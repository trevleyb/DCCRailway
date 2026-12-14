namespace DCCRailway.Server;

/// <summary>
/// What <c>dcc-server &lt;config-folder&gt; [--urls &lt;u&gt;] [--port &lt;n&gt;] [--token &lt;t&gt;]</c> runs with. The token comes from
/// <c>--token</c>, else the <c>DCC_TOKEN</c> environment variable, and is never read from or written to the config folder. Null: no
/// token, everything open. The address: <c>--urls</c> (null when not given) wins, then <c>--port</c>, then the folder's
/// <c>railway.json</c> <c>port</c>, then <see cref="DefaultUrls"/> (see <see cref="AddressFor"/>).
/// </summary>
public sealed record ServerOptions(string ConfigFolder, string? Urls, string? Token, string? WebRoot = null, int? Port = null) {
    public const int DefaultPort = 80;
    public const string DefaultUrls = "http://0.0.0.0:80";
    public const string TokenVariable = "DCC_TOKEN";

    public const string Usage = "usage: dcc-server <config-folder> [--urls <urls>] [--port <n>] [--token <token>] [--web-root <folder>]\n"
                                + "  the address: --urls, else --port <n> (http://0.0.0.0:<n>), else \"port\" in the folder's railway.json, else port 80";

    // The token is a secret: a record's generated ToString would print it into any log line that formats the options.
    public override string ToString() => $"ServerOptions {{ ConfigFolder = {ConfigFolder}, Urls = {Urls ?? "default"}, Port = {Port?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "default"}, Token = {(Token is null ? "none" : "set")}, WebRoot = {WebRoot ?? "default"} }}";

    /// <summary>The address to listen on, given the config folder's <c>port</c> setting: <c>--urls</c>, else <c>--port</c>, else that port, else port 80.</summary>
    public string AddressFor(int? configPort) =>
        Urls ?? "http://0.0.0.0:" + (Port ?? configPort ?? DefaultPort).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Parses the command line; <paramref name="getEnvironment"/> reads an environment variable (a test seam).</summary>
    /// <exception cref="ArgumentException">a missing folder or option value, an unknown option, or more than one folder; the message is the reason.</exception>
    public static ServerOptions Parse(string[] args, Func<string, string?>? getEnvironment = null) {
        ArgumentNullException.ThrowIfNull(args);
        getEnvironment ??= Environment.GetEnvironmentVariable;
        string? folder = null, urls = null, token = null, webRoot = null;
        int? port = null;
        for (var i = 0; i < args.Length; i++) {
            var arg = args[i];
            switch (arg) {
                case "--urls":
                case "--port":
                case "--token":
                case "--web-root":
                    if (i + 1 >= args.Length) throw new ArgumentException($"{arg} needs a value");
                    if (arg == "--urls") urls = args[++i];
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
        if (string.IsNullOrWhiteSpace(folder)) throw new ArgumentException("the config folder is missing");
        token = string.IsNullOrEmpty(token) ? getEnvironment(TokenVariable) : token;
        return new ServerOptions(folder, string.IsNullOrWhiteSpace(urls) ? null : urls, string.IsNullOrEmpty(token) ? null : token,
            string.IsNullOrWhiteSpace(webRoot) ? null : webRoot, port);
    }

    private static int ParsePort(string value) =>
        int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var port) && port is >= 1 and <= 65535
            ? port
            : throw new ArgumentException($"--port must be a number from 1 to 65535, got '{value}'");
}
