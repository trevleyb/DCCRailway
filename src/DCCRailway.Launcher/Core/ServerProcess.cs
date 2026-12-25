using System.Diagnostics;

namespace DCCRailway.Launcher.Core;

/// <summary>Where the server is: not running, starting (not answering yet), running, stopping, or stopped by itself with an exit code.</summary>
public enum ServerState { Stopped, Starting, Running, Stopping, Exited }

/// <summary>
/// The <c>dcc-server</c> the launcher started: its output, kept as a log, and a clean stop. The server is started with
/// <c>--stop-on-input-close</c> and stopped by closing its input, as Ctrl-C stops it; it is killed only if it has not stopped
/// within <see cref="StopWait"/>. The token goes in its environment, not on its command line.
/// </summary>
public sealed class ServerProcess : IAsyncDisposable {
    public static readonly TimeSpan StopWait = TimeSpan.FromSeconds(10);
    public const int LogLines = 2000;

    private readonly Lock _gate = new();
    private readonly LinkedList<string> _log = new();
    private Process? _process;

    public ServerState State { get; private set; } = ServerState.Stopped;
    public int? ExitCode { get; private set; }
    public int Port { get; private set; }

    /// <summary>Raised (on a worker thread) for each line the server prints.</summary>
    public event Action<string>? Line;

    /// <summary>Raised (on a worker thread) when <see cref="State"/> changes.</summary>
    public event Action<ServerState>? Changed;

    public IReadOnlyList<string> Log {
        get { lock (_gate) return _log.ToList(); }
    }

    /// <summary>The command line the server runs with: the layout, its port, the web app and the decoder folder (the token aside).</summary>
    public static IReadOnlyList<string> Arguments(LauncherSettings settings, Install install, int port) {
        var args = new List<string> { Path.GetFullPath(settings.Layout!), "--port", port.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        if (install.WebRoot is { } web) args.AddRange(["--web-root", web]);
        if (settings.Decoders is { Length: > 0 } decoders) args.AddRange(["--decoders", decoders]);
        args.Add("--stop-on-input-close");
        return args;
    }

    /// <summary>Starts the server; it is <see cref="ServerState.Starting"/> until <see cref="MarkAnswering"/>.</summary>
    /// <exception cref="InvalidOperationException">it is running already, or would not start.</exception>
    public void Start(LauncherSettings settings, Install install, int port) {
        if (_process is { HasExited: false }) throw new InvalidOperationException("The server is running already.");
        var start = new ProcessStartInfo(install.Server ?? throw new InvalidOperationException("dcc-server was not found.")) {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(install.Server)!
        };
        foreach (var arg in Arguments(settings, install, port)) start.ArgumentList.Add(arg);
        start.Environment["DCC_TOKEN"] = settings.Token ?? "";
        start.Environment["DOTNET_NOLOGO"] = "1";
        var process = new Process { StartInfo = start, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) Add(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) Add(e.Data); };
        process.Exited += (_, _) => {
            ExitCode = SafeExitCode(process);
            Set(State == ServerState.Stopping || ExitCode == 0 ? ServerState.Stopped : ServerState.Exited);
        };
        Port = port;
        ExitCode = null;
        Add($"Starting {install.Server} {string.Join(' ', start.ArgumentList.Select(Quote))}");
        if (!process.Start()) throw new InvalidOperationException("dcc-server did not start.");
        _process = process;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        Set(ServerState.Starting);
    }

    /// <summary>The server has answered on its port.</summary>
    public void MarkAnswering() {
        if (State == ServerState.Starting) Set(ServerState.Running);
    }

    /// <summary>Stops the server by closing its input; kills it if it is still running after <see cref="StopWait"/>.</summary>
    public async Task StopAsync() {
        var process = _process;
        if (process is null || process.HasExited) return;
        Set(ServerState.Stopping);
        Add("Stopping the server");
        try {
            process.StandardInput.Close();
        } catch (Exception ex) when (ex is IOException or InvalidOperationException) {
            // its input is already closed
        }
        using var wait = new CancellationTokenSource(StopWait);
        try {
            await process.WaitForExitAsync(wait.Token);
        } catch (OperationCanceledException) {
            Add($"The server did not stop within {StopWait.TotalSeconds:0} seconds: ending it");
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
        }
    }

    public void ClearLog() {
        lock (_gate) _log.Clear();
    }

    private void Add(string line) {
        lock (_gate) {
            _log.AddLast(line);
            while (_log.Count > LogLines) _log.RemoveFirst();
        }
        Line?.Invoke(line);
    }

    private void Set(ServerState state) {
        if (State == state) return;
        State = state;
        if (state is ServerState.Stopped or ServerState.Exited) Add(state == ServerState.Stopped ? "The server stopped." : $"The server stopped by itself (exit code {ExitCode}).");
        Changed?.Invoke(state);
    }

    private static int? SafeExitCode(Process p) {
        try {
            return p.ExitCode;
        } catch (InvalidOperationException) {
            return null;
        }
    }

    private static string Quote(string arg) => arg.Contains(' ') ? $"\"{arg}\"" : arg;

    public async ValueTask DisposeAsync() {
        await StopAsync();
        _process?.Dispose();
    }
}
