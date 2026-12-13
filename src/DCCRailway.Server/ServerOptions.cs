namespace DCCRailway.Server;

/// <summary>
/// What <c>dcc-server &lt;config-folder&gt; [--urls &lt;u&gt;] [--token &lt;t&gt;]</c> runs with. The token comes from <c>--token</c>, else the
/// <c>DCC_TOKEN</c> environment variable, and is never read from or written to the config folder. Null: no token, everything open.
/// </summary>
public sealed record ServerOptions(string ConfigFolder, string Urls, string? Token, string? WebRoot = null) {
    public const string DefaultUrls = "http://0.0.0.0:5000";
    public const string TokenVariable = "DCC_TOKEN";

    public const string Usage = "usage: dcc-server <config-folder> [--urls <urls>] [--token <token>] [--web-root <folder>]";

    // The token is a secret: a record's generated ToString would print it into any log line that formats the options.
    public override string ToString() => $"ServerOptions {{ ConfigFolder = {ConfigFolder}, Urls = {Urls}, Token = {(Token is null ? "none" : "set")}, WebRoot = {WebRoot ?? "default"} }}";

    /// <summary>Parses the command line; <paramref name="getEnvironment"/> reads an environment variable (a test seam).</summary>
    /// <exception cref="ArgumentException">a missing folder or option value, an unknown option, or more than one folder; the message is the reason.</exception>
    public static ServerOptions Parse(string[] args, Func<string, string?>? getEnvironment = null) {
        ArgumentNullException.ThrowIfNull(args);
        getEnvironment ??= Environment.GetEnvironmentVariable;
        string? folder = null, urls = null, token = null, webRoot = null;
        for (var i = 0; i < args.Length; i++) {
            var arg = args[i];
            switch (arg) {
                case "--urls":
                case "--token":
                case "--web-root":
                    if (i + 1 >= args.Length) throw new ArgumentException($"{arg} needs a value");
                    if (arg == "--urls") urls = args[++i];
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
        return new ServerOptions(folder, string.IsNullOrWhiteSpace(urls) ? DefaultUrls : urls, string.IsNullOrEmpty(token) ? null : token,
            string.IsNullOrWhiteSpace(webRoot) ? null : webRoot);
    }
}
