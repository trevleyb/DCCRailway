using System.Globalization;
using DCCRailway.Launcher.Core;

namespace DCCRailway.Launcher;

/// <summary>
/// The launcher on the command line: <c>dcc-launch</c> alone opens the window; the commands below run without one. Every
/// command reads and writes the same settings file as the window.
/// </summary>
public static class Cli {
    public const string Usage = """
        usage: dcc-launch                     open the launcher window
               dcc-launch start [--no-browser] [<layout-folder>]
                                              check, start the server, open the browser; Ctrl-C stops it
               dcc-launch check               run the checks and say what they found
               dcc-launch new <name>          make a new, empty layout in the layouts folder and choose it
               dcc-launch --debug build       build the server and publish the web app (in the source tree)
               dcc-launch settings            show the settings and where they are kept
               dcc-launch set <name> <value>  change a setting: layout, layouts, port, token ("" for none), open-browser, start-with-launcher,
                                              decoders, server, web-root ("" clears one)
               dcc-launch help                this
        --debug, with any of these or none, is for working on DCCRailway itself: it offers to build from the source tree.
        """;

    /// <summary>Takes <c>--debug</c> out of the arguments: whether it was there, and the rest.</summary>
    public static (bool Debug, string[] Others) SplitDebug(string[] args) =>
        (args.Contains("--debug", StringComparer.Ordinal), [.. args.Where(a => a != "--debug")]);

    /// <summary>Whether the arguments ask for the command line rather than the window.</summary>
    public static bool Wants(string[] args) => args.Length > 0 && !args[0].StartsWith("-psn_", StringComparison.Ordinal); // macOS once passed -psn_… to apps opened from the Finder

    public static async Task<int> RunAsync(string[] args, Launch launch, TextWriter output, TextReader input, bool interactive) {
        switch (args[0]) {
            case "help" or "--help" or "-h" or "-?":
                output.WriteLine(Usage);
                return 0;
            case "new" when args.Length < 2:
                output.WriteLine("Give the new layout a name: dcc-launch new \"Chelsea and Balmain\"");
                return 2;
            case "new":
                try {
                    var made = launch.NewLayout(string.Join(' ', args.Skip(1)));
                    output.WriteLine($"Made {made} and chose it. Start the server, then add its command station on the web app's Connections page.");
                    return 0;
                } catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException) {
                    output.WriteLine(ex.Message);
                    return 1;
                }
            case "check":
                return Show(await launch.CheckAsync(), output) ? 0 : 1;
            case "build" when !launch.Debug:
                output.WriteLine("Building is for working on DCCRailway itself: run dcc-launch --debug build in the source tree.");
                return 2;
            case "build":
                return await launch.BuildAsync(output.WriteLine) ? 0 : 1;
            case "settings":
                output.WriteLine($"Settings: {launch.SettingsPath}");
                output.WriteLine(File.Exists(launch.SettingsPath) ? File.ReadAllText(launch.SettingsPath) : "(none saved yet: the defaults are used)");
                output.WriteLine($"Server:  {launch.Install.Server ?? "not found"}");
                output.WriteLine($"Web app: {launch.Install.WebRoot ?? "not found"}");
                return 0;
            case "set":
                if (args.Length != 3) {
                    output.WriteLine("usage: dcc-launch set <name> <value>");
                    return 2;
                }
                try {
                    launch.Save(Set(launch.Settings, args[1], args[2]));
                } catch (ArgumentException ex) {
                    output.WriteLine($"error: {ex.Message}");
                    return 2;
                }
                output.WriteLine($"Saved {args[1]} in {launch.SettingsPath}");
                return 0;
            case "start":
                return await StartAsync(args.Skip(1).ToArray(), launch, output, input, interactive);
            default:
                output.WriteLine($"error: unknown command '{args[0]}'");
                output.WriteLine(Usage);
                return 2;
        }
    }

    /// <summary>The settings with one changed, by its command-line name.</summary>
    /// <exception cref="ArgumentException">no such setting, or a value it cannot take.</exception>
    public static LauncherSettings Set(LauncherSettings s, string name, string value) {
        string? Text() => value.Length == 0 ? null : value;
        bool Flag() => value.ToLowerInvariant() switch {
            "true" or "yes" or "on" or "1" => true,
            "false" or "no" or "off" or "0" => false,
            _ => throw new ArgumentException($"{name} is yes or no, not '{value}'")
        };
        return name.ToLowerInvariant() switch {
            "layout" => s with { Layout = Text() is { } f ? Path.GetFullPath(f) : null },
            "port" => s with {
                Port = value.Length == 0 ? null
                    : int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var p) && p is >= 1 and <= 65535 ? p
                    : throw new ArgumentException($"the port is a number from 1 to 65535, not '{value}'")
            },
            "token" => s with { Token = value.Trim() }, // "" is no token, chosen on purpose
            "layouts" => s with { Layouts = Text() is { } d ? Path.GetFullPath(d) : null },
            "open-browser" => s with { OpenBrowser = Flag() },
            "start-with-launcher" => s with { StartWithLauncher = Flag() },
            "decoders" => s with { Decoders = Text() },
            "server" => s with { Server = Text() },
            "web-root" => s with { WebRoot = Text() },
            _ => throw new ArgumentException($"there is no setting '{name}'")
        };
    }

    /// <summary>Prints the checks with a mark each; true when none stops the start.</summary>
    public static bool Show(IReadOnlyList<Check> checks, TextWriter output) {
        foreach (var c in checks) {
            var mark = c.State switch { CheckState.Ok => "ok  ", CheckState.Warning => "note", CheckState.Problem => "STOP", _ => " -  " };
            output.WriteLine($"  {mark}  {c.Name}: {c.Detail}");
        }
        return checks.All(c => c.State != CheckState.Problem);
    }

    private static async Task<int> StartAsync(string[] args, Launch launch, TextWriter output, TextReader input, bool interactive) {
        var browser = !args.Contains("--no-browser");
        if (args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)) is { } folder) launch.Save(launch.Settings with { Layout = Path.GetFullPath(folder) });

        var checks = await launch.CheckAsync();
        // Prompt for what can be fixed here: a layout, a build, a free port.
        if (interactive) {
            if (checks.Any(c => c.Fix == CheckFix.ChooseLayout)) {
                output.Write(launch.DemoSource() is null ? "Layout folder, or a name for a new one: " : "Layout folder, a name for a new one, or Enter for the demo layout: ");
                var answer = input.ReadLine()?.Trim().Trim('"');
                if (string.IsNullOrEmpty(answer) && launch.DemoSource() is not null) {
                    launch.Save(launch.Settings with { Layout = launch.CopyDemo() });
                } else if (!string.IsNullOrEmpty(answer) && (Directory.Exists(answer) || answer.Contains('/') || answer.Contains('\\'))) {
                    launch.Save(launch.Settings with { Layout = Path.GetFullPath(answer) });
                } else if (!string.IsNullOrEmpty(answer)) {
                    try {
                        output.WriteLine($"Made {launch.NewLayout(answer)}. Add its command station on the web app's Connections page.");
                    } catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException) {
                        output.WriteLine(ex.Message);
                    }
                }
                checks = await launch.CheckAsync();
            }
            if (checks.Any(c => c.Fix == CheckFix.Build && c.State == CheckState.Problem) && launch.Install.Repo is not null && Ask("Build it now? [Y/n] ")) {
                if (!await launch.BuildAsync(output.WriteLine)) return 1;
                checks = await launch.CheckAsync();
            }
            if (checks.FirstOrDefault(c => c.Fix == CheckFix.ChoosePort) is { FreePort: { } free } && Ask($"Use port {free} instead? [Y/n] ")) {
                launch.Save(launch.Settings with { Port = free });
                checks = await launch.CheckAsync();
            }
        }
        if (!Show(checks, output)) {
            output.WriteLine("Not started: fix what says STOP, then try again (dcc-launch set …, or the launcher window).");
            return 1;
        }
        if (checks.Any(c => c is { Name: "Port", State: CheckState.Warning })) {
            output.WriteLine($"Already running: {launch.Address}");
            if (browser) launch.OpenBrowser();
            return 0;
        }

        launch.Server.Line += output.WriteLine;
        using var stop = new CancellationTokenSource();
        // Ctrl-C, or the system asking it to end: stop the server cleanly, then end.
        using var interrupt = System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGINT, Stop);
        using var terminate = System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGTERM, Stop);
        if (!await launch.StartAsync(openBrowser: browser && launch.Settings.OpenBrowser)) {
            output.WriteLine(launch.Server.State == ServerState.Exited ? "The server stopped as it started: see above." : "The server did not answer in time.");
            await launch.StopAsync();
            return 1;
        }
        output.WriteLine($"Running: {launch.Address}");
        foreach (var ip in Launch.NetworkAddresses()) output.WriteLine($"  or http://{ip}:{launch.Port}/ from a phone or another computer on this network");
        output.WriteLine("Ctrl-C stops it.");
        try {
            while (launch.Server.State is ServerState.Running or ServerState.Starting) await Task.Delay(500, stop.Token);
        } catch (OperationCanceledException) {
            await launch.StopAsync();
        }
        return launch.Server.State == ServerState.Exited ? 1 : 0;

        void Stop(System.Runtime.InteropServices.PosixSignalContext context) {
            context.Cancel = true;
            stop.Cancel();
        }

        bool Ask(string question) {
            output.Write(question);
            return (input.ReadLine()?.Trim().ToLowerInvariant() ?? "n") is "" or "y" or "yes";
        }
    }
}
