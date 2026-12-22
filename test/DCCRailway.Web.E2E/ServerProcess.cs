using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace DCCRailway.Web.E2E;

/// <summary>
/// A real <c>dcc-server</c> on a copy of <c>samples/layout-demo</c> (or of a config folder the test wrote), serving the web app
/// published for this test run, on a free port of 127.0.0.1. The copy gets a layout name of its own, and every start checks through the API that the server answering
/// on the port is the one it started (the port is free when chosen, but not held until the server binds it). Stopped (killed,
/// by its own PID) on dispose. <see cref="StopAsync"/> and <see cref="StartAgainAsync"/> take it down and bring a new process up
/// on the same port, folder and token (or another token); <see cref="SuspendAsync"/> and <see cref="ResumeAsync"/> freeze and thaw it.
/// </summary>
public sealed class ServerProcess : IAsyncDisposable {
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(60);
    private static int _count;

    private readonly string[] _target; // the folder, or --layouts, the root and the layout
    private string? _token;
    private readonly int _port;
    private readonly StringBuilder _output = new();
    private Process? _process;

    /// <summary>The throttle port, when started with one: 0 for none.</summary>
    private readonly int _throttlePort;

    /// <summary>The throttle port's token (null: none).</summary>
    private readonly string? _throttleToken;

    /// <summary>The throttle port's address, ending in <c>/</c>; null when the server has none.</summary>
    public string? ThrottleUrl => _throttlePort == 0 ? null : $"http://127.0.0.1:{_throttlePort}/";

    /// <summary>A GET on the main port, sending the server's token when it has one.</summary>
    public async Task<HttpResponseMessage> GetAsync(string path) {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        using var request = new HttpRequestMessage(HttpMethod.Get, Url + path);
        if (_token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        return await http.SendAsync(request);
    }

    private ServerProcess(string[] target, string name, string? token, int port, int throttlePort = 0, string? throttleToken = null) {
        _throttlePort = throttlePort;
        _throttleToken = throttleToken;
        _target = target;
        LayoutName = name;
        _token = token;
        _port = port;
    }

    /// <summary>The server's address, with no trailing slash, such as <c>http://127.0.0.1:52011</c>.</summary>
    public string Url => $"http://127.0.0.1:{_port}";

    /// <summary>The name given to this server's copy of the layout, which no other server has: the top bar shows it.</summary>
    public string LayoutName { get; }

    /// <summary>What the server has written to its console so far (for failure messages).</summary>
    public string Output {
        get {
            lock (_output) return _output.ToString();
        }
    }

    /// <summary>
    /// Copies the demo layout (or the config folder <paramref name="layoutFrom"/>, such as one the test wrote; its railway.json
    /// must hold <c>"version": 1,</c>), names the copy, starts a server on it and waits until it answers as this server. With
    /// <paramref name="layoutsRoot"/>, copies that folder of layouts instead, names its <paramref name="layout"/>, and starts the
    /// server with <c>--layouts</c> on the copy and that layout.
    /// </summary>
    /// <param name="throttle">Also open a throttle port (a free local one) serving the throttle app built for this run, with <paramref name="throttleToken"/>.</param>
    public static async Task<ServerProcess> StartAsync(string? token = null, string? layoutFrom = null, string? layoutsRoot = null, string? layout = null,
                                                       bool throttle = false, string? throttleToken = null, string? decoders = null) {
        var n = Interlocked.Increment(ref _count).ToString(System.Globalization.CultureInfo.InvariantCulture);
        // Its own folder: the server writes its logs beside the config folder.
        string folder;
        string[] target;
        if (layoutsRoot is not null) {
            if (layout is null) throw new ArgumentNullException(nameof(layout), "a server on a root of layouts is started on one of them");
            var root = Path.Combine(E2ERun.Output.Folder, "servers", n, "layouts");
            CopyFolder(layoutsRoot, root);
            folder = Path.Combine(root, layout);
            target = ["--layouts", root, layout];
        } else {
            folder = Path.Combine(E2ERun.Output.Folder, "servers", n, "layout");
            CopyFolder(layoutFrom ?? Path.Combine(E2ERun.RepositoryRoot, "samples", "layout-demo"), folder);
            target = [folder];
        }
        if (decoders is not null) target = [..target, "--decoders", decoders];
        var name = $"E2E layout {n} {Guid.NewGuid().ToString("N")[..6]}";
        var railway = Path.Combine(folder, "railway.json");
        var text = File.ReadAllText(railway);
        if (!text.Contains("\"version\": 1,", StringComparison.Ordinal)) throw new InvalidOperationException("railway.json has no \"version\": 1, to name the layout after");
        File.WriteAllText(railway, text.Replace("\"version\": 1,", $"\"version\": 1,\n  \"name\": \"{name}\","));
        var port = FreePort();
        var server = new ServerProcess(target, name, token, port, throttle ? FreePortBut(port) : 0, throttleToken);
        try {
            await server.StartAgainAsync();
        } catch {
            await server.DisposeAsync();
            throw;
        }
        return server;
    }

    /// <summary>Starts a new server process on the same port, folder and token; waits until it answers as this server.</summary>
    public async Task StartAgainAsync() {
        if (_process is not null) throw new InvalidOperationException("The server is already running.");
        var start = new ProcessStartInfo("dotnet") {
            RedirectStandardOutput = true,
            RedirectStandardError  = true,
            UseShellExecute        = false
        };
        foreach (var arg in new[] { E2ERun.Output.ServerDll }.Concat(_target).Concat(["--urls", Url, "--web-root", E2ERun.Output.WebRoot])) start.ArgumentList.Add(arg);
        if (_token is not null) {
            start.ArgumentList.Add("--token");
            start.ArgumentList.Add(_token);
        }
        if (_throttlePort != 0) {
            foreach (var arg in new[] { "--throttle-urls", $"http://127.0.0.1:{_throttlePort}", "--throttle-web-root", E2ERun.Output.ThrottleRoot }) start.ArgumentList.Add(arg);
            if (_throttleToken is not null) {
                start.ArgumentList.Add("--throttle-token");
                start.ArgumentList.Add(_throttleToken);
            }
        }
        start.Environment.Remove("DCC_TOKEN"); // the server's fallback for --token: a token in the caller's shell must not leak in
        start.Environment.Remove("DCC_THROTTLE_TOKEN"); // likewise for --throttle-token
        var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) => Append(e.Data);
        process.ErrorDataReceived += (_, e) => Append(e.Data);
        process.Start();
        E2ERun.Track(process);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        _process = process;
        await WaitUntilAnsweringAsync(process);
        await CheckItIsThisServerAsync(process);
    }

    /// <summary>Starts a new server process on the same port and folder with <paramref name="token"/> (null: none) from now on.</summary>
    public Task StartAgainAsync(string? token) {
        if (_process is not null) throw new InvalidOperationException("The server is already running.");
        _token = token;
        return StartAgainAsync();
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
            E2ERun.Untrack(process);
            process.Dispose();
        }
    }

    /// <summary>
    /// Freezes the server process this object started (SIGSTOP to its PID): its sockets stay open and nothing answers, as when a
    /// server's machine hangs or its network goes. Not on Windows. Always <see cref="ResumeAsync"/> before disposing.
    /// </summary>
    public Task SuspendAsync() => SignalAsync("STOP");

    /// <summary>Thaws the server process frozen by <see cref="SuspendAsync"/> (SIGCONT to its PID).</summary>
    public Task ResumeAsync() => SignalAsync("CONT");

    /// <summary>Stops the server; a failure is written to the test's output, never thrown over the test's own result.</summary>
    public async ValueTask DisposeAsync() {
        try {
            await StopAsync();
        } catch (Exception ex) {
            TestContext.Progress.WriteLine($"Stopping dcc-server on {Url} failed: {ex.Message}");
        }
    }

    private async Task SignalAsync(string signal) {
        if (OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows has no SIGSTOP or SIGCONT.");
        if (_process is not { HasExited: false } process) throw new InvalidOperationException("The server is not running.");
        var kill = new ProcessStartInfo("kill") { UseShellExecute = false, RedirectStandardError = true };
        kill.ArgumentList.Add("-" + signal);
        kill.ArgumentList.Add(process.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        using var run = Process.Start(kill)!;
        var error = run.StandardError.ReadToEndAsync();
        await run.WaitForExitAsync();
        if (run.ExitCode != 0) throw new InvalidOperationException($"kill -{signal} {process.Id} failed: {await error}");
    }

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

    /// <summary>The process is still running and the server on the port has this server's layout name (and accepts its token).</summary>
    private async Task CheckItIsThisServerAsync(Process process) {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        using var request = new HttpRequestMessage(HttpMethod.Get, Url + "/api/state");
        if (_token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        using var reply = await http.SendAsync(request);
        var body = await reply.Content.ReadAsStringAsync();
        string? name = null;
        if (reply.IsSuccessStatusCode) {
            using var json = JsonDocument.Parse(body);
            if (json.RootElement.TryGetProperty("config", out var config) && config.TryGetProperty("name", out var n)) name = n.GetString();
        }
        if (process.HasExited) throw new InvalidOperationException($"dcc-server ended with code {process.ExitCode} after answering (another server holds {Url}?):\n{Output}");
        if (name != LayoutName)
            throw new InvalidOperationException($"The server on {Url} is not the one started: GET /api/state answered {(int)reply.StatusCode} with layout name '{name}', not '{LayoutName}'.\n{Output}");
    }

    private void Append(string? line) {
        if (line is null) return;
        lock (_output) _output.AppendLine(line);
    }

    /// <summary>A free port other than <paramref name="taken"/> (which is free too until its server binds it).</summary>
    private static int FreePortBut(int taken) {
        for (var i = 0; i < 20; i++) {
            var port = FreePort();
            if (port != taken) return port;
        }
        throw new InvalidOperationException("no second free port");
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

    internal static void CopyFolder(string from, string to) {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var folder in Directory.GetDirectories(from)) CopyFolder(folder, Path.Combine(to, Path.GetFileName(folder)));
    }
}
