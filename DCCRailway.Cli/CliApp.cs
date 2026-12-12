using DCCRailway.Cli.Commands;
using Serilog;
using Spectre.Console;
using Spectre.Console.Cli;

namespace DCCRailway.Cli;

/// <summary>The <c>dcc</c> command line: <c>plugins</c>, <c>config check &lt;file|folder&gt;</c>, <c>config split &lt;file&gt; &lt;folder&gt;</c>, <c>run &lt;file&gt; [--script &lt;file&gt;] [--log-console]</c>,
/// <c>connect &lt;url&gt; [--token &lt;t&gt;] [--script &lt;file&gt;]</c>.</summary>
public static class CliApp {
    public static Task<int> RunAsync(string[] args, IAnsiConsole console, CancellationToken ct = default) =>
        RunAsync(args, new CliEnvironment { Console = console }, ct);

    public static Task<int> RunAsync(string[] args, CliEnvironment env, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(env);
        var app = new CommandApp();
        app.Configure(c => {
            c.SetApplicationName("dcc");
            c.ConfigureConsole(env.Console);
            c.SetExceptionHandler((ex, _) => {
                env.Logger.Error(ex, "dcc failed");
                env.Console.MarkupLine($"[red]error: {Markup.Escape(ex.Message)}[/]");
                return 1;
            });
            c.AddCommand<PluginsCommand>("plugins")
             .WithDescription("List discovered controller plugins and the services each supports.")
             .WithData(env);
            c.AddBranch("config", config => {
                config.SetDescription("Configuration files.");
                config.AddCommand<ConfigCheckCommand>("check")
                      .WithDescription("Validate a config; list its connections and entities. Exit code 1 if it has problems.")
                      .WithData(env);
                config.AddCommand<ConfigSplitCommand>("split")
                      .WithDescription("Split a single-file config into a config folder (one file per kind, rule books in rules/).")
                      .WithData(env);
            });
            c.AddCommand<RunCommand>("run")
             .WithDescription("Start the railway service and open an interactive prompt, or run a script and exit.")
             .WithExample("run", "layout.json")
             .WithExample("run", "layout.json", "--script", "smoke.txt")
             .WithData(env);
            c.AddCommand<ConnectCommand>("connect")
             .WithDescription("Open the prompt against a running dcc-server, or run a script against it and exit.")
             .WithExample("connect", "http://railpi:5000")
             .WithExample("connect", "http://railpi:5000", "--token", "secret", "--script", "smoke.txt")
             .WithData(env);
        });
        return app.RunAsync(args, ct);
    }

    /// <summary>File sink <c>dcc-.log</c> (daily) in <see cref="LogFolder"/>; console sink only when asked.</summary>
    public static ILogger CreateLogger(bool logToConsole) {
        var config = new LoggerConfiguration()
                     .MinimumLevel.Debug()
                     .Enrich.FromLogContext()
                     .WriteTo.File(Path.Combine(LogFolder, "dcc-.log"), rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14);
        if (logToConsole) config.WriteTo.Console(standardErrorFromLevel: Serilog.Events.LogEventLevel.Verbose);
        return config.CreateLogger();
    }

    /// <summary>
    /// Where <c>dcc</c> writes its log: <c>DCC_LOG_DIR</c> if set; otherwise the user's log folder
    /// (<c>~/Library/Logs/DCCRailway</c> on macOS, <c>$XDG_STATE_HOME/dccrailway/logs</c> or
    /// <c>~/.local/state/dccrailway/logs</c> elsewhere). Never the app folder, which an installed copy can't write to.
    /// </summary>
    public static string LogFolder => ResolveLogFolder(Environment.GetEnvironmentVariable);

    public static string ResolveLogFolder(Func<string, string?> env) {
        var explicitDir = env("DCC_LOG_DIR");
        if (!string.IsNullOrWhiteSpace(explicitDir)) return explicitDir;
        var home = env("HOME");
        if (string.IsNullOrWhiteSpace(home)) home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsMacOS()) return Path.Combine(home, "Library", "Logs", "DCCRailway");
        var state = env("XDG_STATE_HOME");
        if (string.IsNullOrWhiteSpace(state)) state = Path.Combine(home, ".local", "state");
        return Path.Combine(state, "dccrailway", "logs");
    }

    /// <summary>The daily log file Serilog writes on <paramref name="day"/> (<c>logs/dcc-yyyyMMdd.log</c>).</summary>
    public static string LogFileFor(DateTime day) =>
        Path.Combine(LogFolder, $"dcc-{day.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture)}.log");
}
