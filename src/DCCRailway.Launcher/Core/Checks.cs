using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace DCCRailway.Launcher.Core;

/// <summary>How a check came out: fine, worth knowing (the server still starts), stopping the start, or not checked.</summary>
public enum CheckState { Ok, Warning, Problem, NotChecked }

/// <summary>What the launcher can do about a check: build the programs, choose a layout or use the demo one, take a free port.</summary>
public enum CheckFix { None, Build, ChooseLayout, ChoosePort }

/// <summary>One line of the launcher's checklist.</summary>
public sealed record Check(string Name, CheckState State, string Detail, CheckFix Fix = CheckFix.None) {
    /// <summary>A port that is free, when the fix is <see cref="CheckFix.ChoosePort"/>.</summary>
    public int? FreePort { get; init; }
}

/// <summary>
/// Everything the launcher looks at before it starts the server: the programs are there (and, in a source tree, no older than
/// their source), the layout is a layout and passes the server's own check, the port is free, and each connection's serial port
/// is plugged in or its network address answers. A <see cref="CheckState.Problem"/> stops the start; a warning does not.
/// </summary>
/// <param name="debug">Working on DCCRailway itself (<c>--debug</c>): a source tree's missing or stale build is offered a Build.
/// Otherwise the product is taken as built, and a build's age is not checked.</param>
public sealed class Checks(LauncherSettings settings, Install install, bool debug = false) {
    /// <summary>Lists the serial ports this computer has (a seam for tests).</summary>
    public Func<IReadOnlyList<string>> SerialPorts { get; init; } = SystemSerialPorts;

    /// <summary>Whether something answers at a host and TCP port within the time (a seam for tests).</summary>
    public Func<string, int, TimeSpan, Task<bool>> Answers { get; init; } = TcpAnswersAsync;

    /// <summary>Whether a local port is free to listen on (a seam for tests).</summary>
    public Func<int, bool> PortIsFree { get; init; } = LocalPortIsFree;

    /// <summary>Whether a DCCRailway server answers on the local port (a seam for tests).</summary>
    public Func<int, Task<bool>> OursAnswers { get; init; } = port => ServerStatus.AnswersAsync(port);

    /// <summary>Runs the layout check with the <c>dcc</c> program: its exit code and what it printed (a seam for tests).</summary>
    public Func<string, string, Task<(int Code, string Output)>> RunLayoutCheck { get; init; } = RunCliCheckAsync;

    /// <summary>The port the server will listen on: the settings', else the layout's, else 80.</summary>
    /// <summary>Used when neither the settings nor the layout give a port (80 would need an administrator on most systems).</summary>
    public const int DefaultPort = 8080;

    public int Port(Layout? layout) => settings.Port ?? layout?.Port ?? DefaultPort;

    public async Task<IReadOnlyList<Check>> RunAsync(CancellationToken cancel = default) {
        var checks = new List<Check> { ServerCheck(), WebAppCheck() };
        Layout? layout = null;
        if (!Core.Layout.IsLayout(settings.Layout)) {
            checks.Add(settings.Layout is { Length: > 0 } folder
                ? new Check("Layout", CheckState.Problem, Directory.Exists(folder) ? $"{folder} has no railway.json, so it is not a layout." : $"{folder} is not there.", CheckFix.ChooseLayout)
                : new Check("Layout", CheckState.Problem, "No layout chosen yet.", CheckFix.ChooseLayout));
        } else {
            try {
                layout = Core.Layout.Read(settings.Layout!);
                checks.Add(new Check("Layout", CheckState.Ok, $"{layout.Name ?? Path.GetFileName(layout.Folder)}, in {layout.Folder}"));
                checks.Add(await LayoutCheckAsync(layout));
            } catch (InvalidDataException ex) {
                checks.Add(new Check("Layout", CheckState.Problem, ex.Message, CheckFix.ChooseLayout));
            }
        }
        checks.Add(await PortCheckAsync(Port(layout)));
        if (layout is not null) {
            foreach (var connection in layout.Connections) {
                cancel.ThrowIfCancellationRequested();
                checks.Add(await ConnectionCheckAsync(connection));
            }
        }
        return checks;
    }

    private Check ServerCheck() {
        if (install.Server is null || !File.Exists(install.Server)) {
            if (install.Repo is not null) {
                return debug
                    ? new Check("Server", CheckState.Problem, "dcc-server has not been built yet.", CheckFix.Build)
                    : new Check("Server", CheckState.Problem, "dcc-server has not been built yet: build it, or start the launcher with --debug to build it from here.");
            }
            return new Check("Server", CheckState.Problem, settings.Server is { Length: > 0 } s ? $"{s} is not there." : "dcc-server was not found beside the launcher.");
        }
        return debug && install.ServerIsOlderThanSource()
            ? new Check("Server", CheckState.Warning, "dcc-server is older than its source: build it again to run the latest.", CheckFix.Build)
            : new Check("Server", CheckState.Ok, install.Server);
    }

    private Check WebAppCheck() {
        if (install.WebRoot is null || !Install.HasWebApp(install.WebRoot)) {
            if (install.Repo is not null) {
                return debug
                    ? new Check("Web app", CheckState.Problem, "The web app has not been published yet.", CheckFix.Build)
                    : new Check("Web app", CheckState.Problem, "The web app has not been published yet: publish it, or start the launcher with --debug to build it from here.");
            }
            return new Check("Web app", CheckState.Problem, "The web app (wwwroot) was not found beside the server.");
        }
        return debug && install.WebAppIsOlderThanSource()
            ? new Check("Web app", CheckState.Warning, "The web app is older than its source: build it again to see the latest.", CheckFix.Build)
            : new Check("Web app", CheckState.Ok, install.WebRoot);
    }

    private async Task<Check> LayoutCheckAsync(Layout layout) {
        if (install.Cli is null) return new Check("Layout check", CheckState.NotChecked, "Not checked: the dcc program was not found. The server checks it as it starts.");
        var (code, output) = await RunLayoutCheck(install.Cli, layout.Folder);
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (code == 0) {
            // "warning: …", or a rule book's "file:line:col: warning: …"
            var warnings = lines.Where(l => l.StartsWith("warning:", StringComparison.OrdinalIgnoreCase) || l.Contains(": warning: ", StringComparison.Ordinal)).ToList();
            return warnings.Count == 0 ? new Check("Layout check", CheckState.Ok, "No problems.")
                : new Check("Layout check", CheckState.Warning, $"{warnings.Count} {(warnings.Count == 1 ? "warning" : "warnings")}: {string.Join(" ", warnings.Take(3))}");
        }
        // Everything it said: the reason is often on the line after "Error:".
        return new Check("Layout check", CheckState.Problem, lines.Length == 0 ? "The check failed." : string.Join(" ", lines.Take(8)));
    }

    private async Task<Check> PortCheckAsync(int port) {
        if (PortIsFree(port)) return new Check("Port", CheckState.Ok, $"{port} is free.");
        if (await OursAnswers(port)) return new Check("Port", CheckState.Warning, $"A DCCRailway server is already running on {port}.");
        var free = Enumerable.Range(port == 80 ? 8080 : port + 1, 200).Where(p => p <= 65535).FirstOrDefault(PortIsFree);
        return new Check("Port", CheckState.Problem, $"{port} is in use by another program.", CheckFix.ChoosePort) { FreePort = free == 0 ? null : free };
    }

    private async Task<Check> ConnectionCheckAsync(LayoutConnection c) {
        var name = $"Connection {c.Id}";
        if (c.IsPractice) return new Check(name, CheckState.Ok, "A practice railway: nothing to plug in.");
        if (c.Host is { Length: > 0 } host) {
            var port = c.NetworkPort ?? 0;
            if (port <= 0) return new Check(name, CheckState.Warning, $"{host} has no network port set.");
            return await Answers(host, port, TimeSpan.FromSeconds(2))
                ? new Check(name, CheckState.Ok, $"{host}:{port} answers.")
                : new Check(name, CheckState.Warning, $"Nothing answers at {host}:{port}. Is the command station on and on this network? The server keeps trying.");
        }
        if (c.SerialPort is { Length: > 0 } serial) {
            var ports = SerialPorts();
            if (ports.Contains(serial, StringComparer.OrdinalIgnoreCase) || (!OperatingSystem.IsWindows() && File.Exists(serial)))
                return new Check(name, CheckState.Ok, $"{serial} is plugged in.");
            var here = ports.Where(p => !p.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase) && !p.Contains("debug-console", StringComparison.OrdinalIgnoreCase)
                                        && !p.StartsWith("/dev/tty.", StringComparison.Ordinal)).ToList();
            return new Check(name, CheckState.Warning,
                $"{serial} is not plugged in. {(here.Count == 0 ? "No serial ports are plugged in." : "Plugged in: " + string.Join(", ", here) + ".")} The server keeps trying; choose the port on the Connections page.");
        }
        return new Check(name, CheckState.NotChecked, $"{c.Plugin}: no port or address to check.");
    }

    public static IReadOnlyList<string> SystemSerialPorts() {
        try {
            return System.IO.Ports.SerialPort.GetPortNames();
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException) {
            return [];
        }
    }

    public static async Task<bool> TcpAnswersAsync(string host, int port, TimeSpan within) {
        using var client = new TcpClient();
        using var timeout = new CancellationTokenSource(within);
        try {
            await client.ConnectAsync(host, port, timeout.Token);
            return true;
        } catch (Exception ex) when (ex is SocketException or OperationCanceledException) {
            return false;
        }
    }

    public static bool LocalPortIsFree(int port) {
        try {
            using var listener = new TcpListener(IPAddress.Any, port);
            listener.Start();
            listener.Stop();
            return true;
        } catch (SocketException) {
            return false;
        }
    }

    /// <summary><c>dcc config check &lt;folder&gt;</c>, given 60 seconds.</summary>
    public static async Task<(int Code, string Output)> RunCliCheckAsync(string cli, string folder) {
        var start = new ProcessStartInfo(cli) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in new[] { "config", "check", folder }) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("dcc did not start");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try {
            await process.WaitForExitAsync(timeout.Token);
        } catch (OperationCanceledException) {
            process.Kill(entireProcessTree: true);
            return (1, "error: the layout check took more than a minute");
        }
        return (process.ExitCode, await output + await errors);
    }
}
