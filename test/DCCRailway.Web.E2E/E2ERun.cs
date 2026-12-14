using System.Diagnostics;
using Microsoft.Playwright;

namespace DCCRailway.Web.E2E;

/// <summary>
/// Once per test run: a fresh folder under the system temp directory, holding dcc-server built and the web app published for
/// this run (never the repository's <c>publish/web</c>), and one headless browser. The folder is removed when the run ends.
/// The browser is the installed Google Chrome by default; <c>DCC_E2E_BROWSER_CHANNEL</c> names another Playwright channel
/// (such as <c>msedge</c> or <c>chrome-beta</c>).
/// </summary>
[SetUpFixture]
public sealed class E2ERun {
    public const string ChannelVariable = "DCC_E2E_BROWSER_CHANNEL";

    private static readonly SemaphoreSlim BuildLock = new(1, 1);
    private static Built? _built;
    private static string? _folder;
    private static IPlaywright? _playwright;
    private static IBrowser? _browser;

    /// <summary>What the run built: its folder, the server's entry assembly and the published web app's files.</summary>
    public sealed record Built(string Folder, string ServerDll, string WebRoot);

    /// <summary>The repository root: the folder above this assembly that holds <c>DCCRailway.sln</c>.</summary>
    public static string RepositoryRoot { get; } = FindRoot();

    public static IBrowser Browser => _browser ?? throw new InvalidOperationException("The browser has not been started.");

    /// <summary>Where screenshots go: ignored by git.</summary>
    public static string ScreenshotFolder => Path.Combine(RepositoryRoot, "test", "DCCRailway.Web.E2E", "screenshots");

    [OneTimeSetUp]
    public async Task StartAsync() {
        // Long enough for the app to load and for the lost link to be noticed (up to 12 s of silence).
        Assertions.SetDefaultExpectTimeout(20_000);
        _playwright = await Playwright.CreateAsync();
        var channel = Environment.GetEnvironmentVariable(ChannelVariable) is { Length: > 0 } named ? named : "chrome";
        _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Channel = channel, Headless = true });
        await BuiltAsync();
    }

    [OneTimeTearDown]
    public async Task StopAsync() {
        if (_browser is not null) await _browser.DisposeAsync();
        _playwright?.Dispose();
        if (_folder is not null && Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    /// <summary>Builds the server and publishes the web app into this run's folder, the first time it is asked.</summary>
    public static async Task<Built> BuiltAsync() {
        await BuildLock.WaitAsync();
        try {
            if (_built is not null) return _built;
            _folder = Path.Combine(Path.GetTempPath(), "dcc-e2e-" + Guid.NewGuid().ToString("N")[..12]);
            Directory.CreateDirectory(_folder);
            var server = Path.Combine(_folder, "server");
            var web = Path.Combine(_folder, "web");
            await DotnetAsync("build", Path.Combine(RepositoryRoot, "src", "DCCRailway.Server", "DCCRailway.Server.csproj"), server);
            await DotnetAsync("publish", Path.Combine(RepositoryRoot, "src", "DCCRailway.Web.Wasm", "DCCRailway.Web.Wasm.csproj"), web);
            _built = new Built(_folder, Path.Combine(server, "dcc-server.dll"), Path.Combine(web, "wwwroot"));
            return _built;
        } finally {
            BuildLock.Release();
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
        await process.WaitForExitAsync();
        if (process.ExitCode != 0) throw new InvalidOperationException($"dotnet {verb} {project} failed ({process.ExitCode}):\n{await stdout}\n{await stderr}");
    }

    private static string FindRoot() {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent) {
            if (File.Exists(Path.Combine(dir.FullName, "DCCRailway.sln"))) return dir.FullName;
        }
        throw new InvalidOperationException("DCCRailway.sln not found above " + AppContext.BaseDirectory);
    }
}
