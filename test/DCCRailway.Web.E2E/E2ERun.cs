using System.Diagnostics;
using Microsoft.Playwright;

namespace DCCRailway.Web.E2E;

/// <summary>
/// Once per test run: a fresh folder under the system temp directory, holding dcc-server built and the web app published for
/// this run (never the repository's <c>publish/web</c>), and one headless browser. The folder, and any server still running,
/// are removed when the run ends: at the end of the fixture, or when the test host exits or is interrupted.
/// The tests run only when <c>DCC_E2E=1</c> (scripts/test.sh --e2e sets it); otherwise every one is ignored, so a bare
/// <c>dotnet test DCCRailway.sln</c> needs no browser. The browser is the installed Google Chrome by default;
/// <c>DCC_E2E_BROWSER_CHANNEL</c> names another Playwright channel (such as <c>msedge</c> or <c>chrome-beta</c>).
/// </summary>
[SetUpFixture]
public sealed class E2ERun {
    public const string EnableVariable = "DCC_E2E";
    public const string ChannelVariable = "DCC_E2E_BROWSER_CHANNEL";

    private static readonly TimeSpan BuildTimeout = TimeSpan.FromMinutes(10);
    private static readonly object Lock = new();
    private static readonly HashSet<Process> Running = [];
    private static Built? _built;
    private static string? _folder;
    private static IPlaywright? _playwright;
    private static IBrowser? _browser;

    /// <summary>What the run built: its folder, the server's entry assembly, and the published web app's and throttle app's files.</summary>
    public sealed record Built(string Folder, string ServerDll, string WebRoot, string ThrottleRoot);

    /// <summary>The repository root: the folder above this assembly that holds <c>DCCRailway.sln</c>.</summary>
    public static string RepositoryRoot { get; } = FindRoot();

    public static IBrowser Browser => _browser ?? throw new InvalidOperationException("The browser has not been started.");

    /// <summary>The server and web app built for this run (by the fixture's one-time set-up, before any test).</summary>
    public static Built Output => _built ?? throw new InvalidOperationException("The run has not been built.");

    /// <summary>Where screenshots go: ignored by git.</summary>
    public static string ScreenshotFolder => Path.Combine(RepositoryRoot, "test", "DCCRailway.Web.E2E", "screenshots");

    /// <summary>This system's screenshot baselines: kept in git, one folder per system (fonts render differently on each).</summary>
    public static string BaselineFolder => Path.Combine(RepositoryRoot, "test", "DCCRailway.Web.E2E", "baselines", ScreenshotCheck.System);

    [OneTimeSetUp]
    public async Task StartAsync() {
        if (Environment.GetEnvironmentVariable(EnableVariable) != "1")
            Assert.Ignore($"End-to-end tests need a browser and run only with {EnableVariable}=1: use scripts/test.sh --e2e.");
        // Long enough for the app to load; the lost-link waits have their own limit (SmokeTests.LostLinkLimit).
        Assertions.SetDefaultExpectTimeout(20_000);
        Console.CancelKeyPress += (_, _) => CleanUp();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => CleanUp();

        var folder = Path.Combine(Path.GetTempPath(), "dcc-e2e-" + Guid.NewGuid().ToString("N")[..12]);
        lock (Lock) _folder = folder;
        Directory.CreateDirectory(folder);
        var server = Path.Combine(folder, "server");
        var web = Path.Combine(folder, "web");
        var throttle = Path.Combine(folder, "throttle");
        await DotnetAsync("build", Path.Combine(RepositoryRoot, "src", "DCCRailway.Server", "DCCRailway.Server.csproj"), server);
        await DotnetAsync("publish", Path.Combine(RepositoryRoot, "src", "DCCRailway.Web.Wasm", "DCCRailway.Web.Wasm.csproj"), web);
        await DotnetAsync("publish", Path.Combine(RepositoryRoot, "src", "DCCRailway.Throttle.Wasm", "DCCRailway.Throttle.Wasm.csproj"), throttle);
        _built = new Built(folder, Path.Combine(server, "dcc-server.dll"), Path.Combine(web, "wwwroot"), Path.Combine(throttle, "wwwroot"));

        _playwright = await Playwright.CreateAsync();
        var channel = Environment.GetEnvironmentVariable(ChannelVariable) is { Length: > 0 } named ? named : "chrome";
        _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Channel = channel, Headless = true });
    }

    [OneTimeTearDown]
    public async Task StopAsync() {
        try {
            if (_browser is not null) await _browser.DisposeAsync();
            _playwright?.Dispose();
        } catch (Exception ex) {
            TestContext.Progress.WriteLine($"Closing the browser failed: {ex.Message}");
        }
        CleanUp();
    }

    /// <summary>A server process this run started: killed by <see cref="CleanUp"/> if it is still running then.</summary>
    public static void Track(Process process) {
        lock (Lock) Running.Add(process);
    }

    public static void Untrack(Process process) {
        lock (Lock) Running.Remove(process);
    }

    /// <summary>Kills every server this run started that is still running (by its own PID), and removes the run's folder. Never throws.</summary>
    private static void CleanUp() {
        Process[] running;
        string? folder;
        lock (Lock) {
            running = [.. Running];
            Running.Clear();
            folder = _folder;
            _folder = null;
        }
        foreach (var process in running) {
            try {
                if (!process.HasExited) {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit(5000);
                }
            } catch (Exception ex) {
                TestContext.Progress.WriteLine($"Stopping dcc-server (PID {SafeId(process)}) failed: {ex.Message}");
            }
        }
        try {
            if (folder is not null && Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        } catch (Exception ex) {
            TestContext.Progress.WriteLine($"Removing {folder} failed: {ex.Message}");
        }
    }

    private static string SafeId(Process process) {
        try {
            return process.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        } catch (InvalidOperationException) {
            return "?";
        }
    }

    private static async Task DotnetAsync(string verb, string project, string output) {
        var start = new ProcessStartInfo("dotnet") {
            RedirectStandardOutput = true,
            RedirectStandardError  = true,
            UseShellExecute        = false,
            WorkingDirectory       = RepositoryRoot
        };
        foreach (var arg in new[] { verb, project, "-c", "Release", "-o", output, "-nologo", "-v", "quiet" }) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(BuildTimeout);
        try {
            await process.WaitForExitAsync(timeout.Token);
        } catch (OperationCanceledException) {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            throw new TimeoutException($"dotnet {verb} {project} did not finish within {BuildTimeout.TotalMinutes} minutes:\n{await stdout}\n{await stderr}");
        }
        if (process.ExitCode != 0) throw new InvalidOperationException($"dotnet {verb} {project} failed ({process.ExitCode}):\n{await stdout}\n{await stderr}");
    }

    private static string FindRoot() {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent) {
            if (File.Exists(Path.Combine(dir.FullName, "DCCRailway.sln"))) return dir.FullName;
        }
        throw new InvalidOperationException("DCCRailway.sln not found above " + AppContext.BaseDirectory);
    }
}
