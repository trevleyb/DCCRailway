using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace DCCRailway.Web.E2E;

/// <summary>
/// A real <c>dcc-server</c> on a copy of <c>samples/layout-demo</c>, serving the web app published for this test run, on a free
/// port of 127.0.0.1. Stopped (killed, by its own PID) on dispose. <see cref="StopAsync"/> and <see cref="StartAgainAsync"/>
/// take it down and bring a new process up on the same port, folder and token, as a restart of the real thing would.
/// </summary>
public sealed class ServerProcess : IAsyncDisposable {
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(60);
    private static int _count;

    private readonly string _layout;
    private readonly string? _token;
    private readonly int _port;
    private readonly StringBuilder _output = new();
    private Process? _process;

    private ServerProcess(string layout, string? token, int port) {
        _layout = layout;
        _token = token;
        _port = port;
    }

    /// <summary>The server's address, with no trailing slash, such as <c>http://127.0.0.1:52011</c>.</summary>
    public string Url => $"http://127.0.0.1:{_port}";

    /// <summary>What the server has written to its console so far (for failure messages).</summary>
    public string Output {
        get {
            lock (_output) return _output.ToString();
        }
    }

    /// <summary>Copies the demo layout, starts a server on it and waits until <c>GET /api/auth</c> answers.</summary>
    public static async Task<ServerProcess> StartAsync(string? token = null) {
        var run = await E2ERun.BuiltAsync();
        // Its own folder: the server writes its logs beside the config folder.
        var home = Path.Combine(run.Folder, "servers", Interlocked.Increment(ref _count).ToString(System.Globalization.CultureInfo.InvariantCulture));
        var layout = Path.Combine(home, "layout");
        CopyFolder(Path.Combine(E2ERun.RepositoryRoot, "samples", "layout-demo"), layout);
        var server = new ServerProcess(layout, token, FreePort());
        try {
            await server.StartAgainAsync();
        } catch {
            await server.DisposeAsync();
            throw;
        }
        return server;
    }

    /// <summary>Starts a new server process on the same port, folder and token; waits until <c>GET /api/auth</c> answers.</summary>
    public async Task StartAgainAsync() {
        if (_process is not null) throw new InvalidOperationException("The server is already running.");
        var run = await E2ERun.BuiltAsync();
        var start = new ProcessStartInfo("dotnet") {
            RedirectStandardOutput = true,
            RedirectStandardError  = true,
            UseShellExecute        = false
        };
        foreach (var arg in new[] { run.ServerDll, _layout, "--urls", Url, "--web-root", run.WebRoot }) start.ArgumentList.Add(arg);
        if (_token is not null) {
            start.ArgumentList.Add("--token");
            start.ArgumentList.Add(_token);
        }
        start.Environment.Remove("DCC_TOKEN"); // the server's fallback for --token: a token in the caller's shell must not leak in
        var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) => Append(e.Data);
        process.ErrorDataReceived += (_, e) => Append(e.Data);
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        _process = process;
        await WaitUntilAnsweringAsync(process);
    }

    /// <summary>Kills the server process (its own PID) and waits for it to end, as a pulled plug would.</summary>
    public async Task StopAsync() {
        if (_process is not { } process) return;
        _process = null;
        try {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await process.WaitForExitAsync(wait.Token);
        } finally {
            process.Dispose();
        }
    }

    public ValueTask DisposeAsync() => new(StopAsync());

    private async Task WaitUntilAnsweringAsync(Process process) {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        var deadline = DateTime.UtcNow + StartTimeout;
        while (true) {
            if (process.HasExited) throw new InvalidOperationException($"dcc-server ended with code {process.ExitCode} before answering:\n{Output}");
            try {
                using var reply = await http.GetAsync(Url + "/api/auth");
                if (reply.StatusCode == HttpStatusCode.OK) return;
            } catch (HttpRequestException) {
                // not listening yet
            } catch (TaskCanceledException) {
                // not answering yet
            }
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"dcc-server did not answer GET /api/auth within {StartTimeout.TotalSeconds} s:\n{Output}");
            await Task.Delay(200);
        }
    }

    private void Append(string? line) {
        if (line is null) return;
        lock (_output) _output.AppendLine(line);
    }

    private static int FreePort() {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        } finally {
            listener.Stop();
        }
    }

    private static void CopyFolder(string from, string to) {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var folder in Directory.GetDirectories(from)) CopyFolder(folder, Path.Combine(to, Path.GetFileName(folder)));
    }
}
