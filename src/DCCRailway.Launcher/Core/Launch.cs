using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace DCCRailway.Launcher.Core;

/// <summary>
/// What the launcher does, for its window and its command line alike: keeps the settings, finds the programs, runs the checks,
/// builds (in a source tree), starts and stops the server, waits for it to answer, opens the browser, and reads its status.
/// </summary>
public sealed class Launch : IAsyncDisposable {
    public static readonly TimeSpan AnswerWait = TimeSpan.FromSeconds(90);

    public Launch(string settingsPath, string launcherFolder, string currentFolder) {
        SettingsPath = settingsPath;
        LauncherFolder = launcherFolder;
        CurrentFolder = currentFolder;
        try {
            Settings = SettingsFile.Load(settingsPath);
        } catch (InvalidDataException ex) {
            Settings = new LauncherSettings();
            LoadProblem = ex.Message;
        }
        Install = Install.Find(Settings, launcherFolder, currentFolder);
        if (Settings.Token is null && LoadProblem is null) {
            // First time: a token, so the railway is not open to everyone on the network. The browser is given it in the address.
            try {
                Save(Settings with { Token = NewToken() });
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                // settings that cannot be written: run open, as before
            }
        }
    }

    /// <summary>A new token: 16 letters and digits, easy to read out (no 0/O or 1/l/I).</summary>
    public static string NewToken() {
        const string letters = "abcdefghijkmnpqrstuvwxyz23456789";
        return string.Create(16, 0, (span, _) => {
            for (var i = 0; i < span.Length; i++) span[i] = letters[System.Security.Cryptography.RandomNumberGenerator.GetInt32(letters.Length)];
        });
    }

    /// <summary>The folder whose layouts Status offers: the settings' own, else the one holding the layout, else ~/railways.</summary>
    public string LayoutsFolder =>
        Settings.Layouts is { Length: > 0 } own ? own
        : Settings.Layout is { Length: > 0 } layout ? Path.GetDirectoryName(Path.GetFullPath(layout.TrimEnd('/', '\\'))) ?? layout
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "railways");

    /// <summary>
    /// Makes a new, empty layout in <see cref="LayoutsFolder"/> and chooses it: a folder named from <paramref name="name"/>
    /// (lower case, each run of other characters one <c>-</c>, as the server names files) holding a <c>railway.json</c> with
    /// the name. Its command station is added afterwards, on the web app's Connections page. Returns the folder.
    /// </summary>
    /// <exception cref="ArgumentException">a name with no letter or digit.</exception>
    /// <exception cref="InvalidOperationException">a folder of that name is there already.</exception>
    public string NewLayout(string name) {
        var trimmed = name.Trim();
        var slug = System.Text.RegularExpressions.Regex.Replace(trimmed.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        if (slug.Length == 0) throw new ArgumentException("Give the layout a name with a letter or a digit in it.", nameof(name));
        var folder = Path.Combine(LayoutsFolder, slug);
        if (Directory.Exists(folder)) throw new InvalidOperationException($"{folder} is there already: choose it, or give the new layout another name.");
        Directory.CreateDirectory(folder);
        var json = new System.Text.Json.Nodes.JsonObject { ["version"] = 1, ["name"] = trimmed };
        File.WriteAllText(Path.Combine(folder, "railway.json"), json.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }) + "\n");
        Save(Settings with { Layout = folder });
        return folder;
    }

    /// <summary>The address to open in the browser: <see cref="Address"/>, with the token after <c>#token=</c> when there is one.</summary>
    public Uri BrowserAddress => new(WithToken(Address.ToString()));

    /// <summary>An address with the token after <c>#token=</c> (the web app keeps it and takes it out of the address).</summary>
    public string WithToken(string address) =>
        Settings.Token is { Length: > 0 } token ? address + "#token=" + Uri.EscapeDataString(token) : address;

    public string SettingsPath { get; }

    /// <summary>Why the settings file could not be read (the defaults are in use, and the file is left as it is); null when it could.</summary>
    public string? LoadProblem { get; }
    public string LauncherFolder { get; }
    public string CurrentFolder { get; }
    public LauncherSettings Settings { get; private set; }
    public Install Install { get; private set; }
    public ServerProcess Server { get; } = new();

    /// <summary>The port the server runs on now, else the one it would start on.</summary>
    public int Port => Server.State is ServerState.Starting or ServerState.Running or ServerState.Stopping ? Server.Port : NewChecks().Port(LayoutOrNull());

    public Uri Address => ServerStatus.Address(Port);

    /// <summary>Saves new settings and finds the programs again with them.</summary>
    public void Save(LauncherSettings settings) {
        SettingsFile.Save(SettingsPath, settings);
        Settings = settings;
        Install = Install.Find(settings, LauncherFolder, CurrentFolder);
    }

    /// <summary>Working on DCCRailway itself (<c>--debug</c>): building from the source tree is offered.</summary>
    public bool Debug { get; init; }

    public Checks NewChecks() => new(Settings, Install, Debug);

    public Task<IReadOnlyList<Check>> CheckAsync(CancellationToken cancel = default) => NewChecks().RunAsync(cancel);

    private Layout? LayoutOrNull() {
        try {
            return Layout.IsLayout(Settings.Layout) ? Layout.Read(Settings.Layout!) : null;
        } catch (InvalidDataException) {
            return null;
        }
    }

    /// <summary>
    /// Starts the server and waits until it answers (true), it stops by itself, or <see cref="AnswerWait"/> passes (false). Opens
    /// the browser when it answers, if <paramref name="openBrowser"/> (else the settings) says so.
    /// </summary>
    public async Task<bool> StartAsync(int? port = null, bool? openBrowser = null, CancellationToken cancel = default) {
        var on = port ?? Port;
        Server.Start(Settings, Install, on);
        var until = DateTime.UtcNow + AnswerWait;
        while (DateTime.UtcNow < until && Server.State == ServerState.Starting) {
            if (await ServerStatus.AnswersAsync(on, cancel)) {
                Server.MarkAnswering();
                if (openBrowser ?? Settings.OpenBrowser) OpenBrowser();
                return true;
            }
            await Task.Delay(500, cancel);
        }
        return false;
    }

    public Task StopAsync() => Server.StopAsync();

    public Task<RailwayStatus?> StatusAsync(CancellationToken cancel = default) => ServerStatus.ReadAsync(Port, Settings.Token is { Length: > 0 } t ? t : null, cancel);

    /// <summary>Opens the web app in the default browser (or another address, such as a folder to show).</summary>
    public void OpenBrowser(Uri? address = null) => Open((address ?? BrowserAddress).ToString());

    /// <summary>Opens a file, a folder or an address with what the system uses for it.</summary>
    public static void Open(string what) {
        try {
            if (OperatingSystem.IsLinux()) Process.Start(new ProcessStartInfo("xdg-open", what) { UseShellExecute = false })?.Dispose();
            else Process.Start(new ProcessStartInfo(what) { UseShellExecute = true })?.Dispose();
        } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) {
            // nothing to open it with: the address is shown in the window and printed on the command line
        }
    }

    /// <summary>This computer's addresses a phone or another computer on the same network can use (IPv4, not loopback).</summary>
    public static IReadOnlyList<string> NetworkAddresses() {
        try {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !System.Net.IPAddress.IsLoopback(a.Address)
                            && !a.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                .Select(a => a.Address.ToString()).Distinct().ToList();
        } catch (NetworkInformationException) {
            return [];
        }
    }

    /// <summary>The demo layout that comes with DCCRailway (in the source tree's or the package's <c>samples</c>); null when there is none.</summary>
    public string? DemoSource() =>
        new[] { Install.Repo is null ? null : Path.Combine(Install.Repo, "samples", "layout-demo"), Path.Combine(LauncherFolder, "samples", "layout-demo"),
                Path.Combine(LauncherFolder, "..", "samples", "layout-demo"), Path.Combine(LauncherFolder, "..", "Resources", "samples", "layout-demo") }
            .FirstOrDefault(f => f is not null && Layout.IsLayout(f)) is { } found ? Path.GetFullPath(found) : null;

    /// <summary>
    /// Copies the demo layout to <c>~/railways/layout-demo</c> (edits save to disk, so never run the original) and returns that
    /// folder; an existing copy is kept and used.
    /// </summary>
    public string CopyDemo() {
        var source = DemoSource() ?? throw new InvalidOperationException("The demo layout was not found.");
        var target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "railways", "layout-demo");
        if (Layout.IsLayout(target)) return target;
        if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any()) throw new InvalidOperationException($"{target} is there already and is not a layout.");
        CopyFolder(source, target);
        return target;
    }

    private static void CopyFolder(string from, string to) {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var dir in Directory.EnumerateDirectories(from)) CopyFolder(dir, Path.Combine(to, Path.GetFileName(dir)));
    }

    /// <summary>
    /// In a source tree: builds the server and the <c>dcc</c> prompt, and publishes the web app to <c>publish/web</c>, as the old
    /// scripts did. Each line of the build's output goes to <paramref name="line"/>. True when every step worked.
    /// </summary>
    public async Task<bool> BuildAsync(Action<string> line, CancellationToken cancel = default) {
        if (Install.Repo is not { } repo) throw new InvalidOperationException("Building needs the DCCRailway source.");
        if (Dotnet.Find() is not { } dotnet) {
            line("The .NET SDK (dotnet) was not found. Install .NET 11 from https://dot.net, or put dotnet on the PATH.");
            return false;
        }
        var web = Path.Combine(repo, "publish", "web");
        var steps = new[] {
            ("the server", new[] { "build", Path.Combine(repo, "src", "DCCRailway.Server"), "-nologo", "-v", "quiet" }),
            ("the dcc prompt", new[] { "build", Path.Combine(repo, "src", "DCCRailway.Cli"), "-nologo", "-v", "quiet" }),
            ("the web app", new[] { "publish", Path.Combine(repo, "src", "DCCRailway.Web.Wasm"), "-c", "Release", "-o", web, "-nologo", "-v", "quiet" })
        };
        foreach (var (what, args) in steps) {
            line($"Building {what}…");
            if (await Dotnet.RunAsync(dotnet, args, repo, line, cancel) != 0) {
                line($"Building {what} failed.");
                return false;
            }
        }
        Install = Install.Find(Settings, LauncherFolder, CurrentFolder);
        line("Built.");
        return true;
    }

    public async ValueTask DisposeAsync() => await Server.DisposeAsync();
}

/// <summary>Finding and running the .NET SDK, which an app opened from the Finder or the Start menu may not have on its PATH.</summary>
public static class Dotnet {
    public static string? Find() {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var exe = Install.Exe("dotnet");
        var candidates = new List<string?> {
            Environment.GetEnvironmentVariable("DOTNET_ROOT") is { Length: > 0 } root ? Path.Combine(root, exe) : null,
            Path.Combine(home, ".dotnet", exe)
        };
        candidates.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Select(p => Path.Combine(p, exe)));
        candidates.AddRange(OperatingSystem.IsWindows()
            ? [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", exe)]
            : ["/usr/local/share/dotnet/dotnet", "/usr/local/bin/dotnet", "/opt/homebrew/bin/dotnet", "/usr/share/dotnet/dotnet", "/usr/lib/dotnet/dotnet"]);
        return candidates.FirstOrDefault(c => c is not null && File.Exists(c));
    }

    public static async Task<int> RunAsync(string dotnet, IEnumerable<string> args, string folder, Action<string> line, CancellationToken cancel) {
        var start = new ProcessStartInfo(dotnet) { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        start.Environment["DOTNET_NOLOGO"] = "1";
        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) line(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) line(e.Data); };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try {
            await process.WaitForExitAsync(cancel);
        } catch (OperationCanceledException) {
            process.Kill(entireProcessTree: true);
            throw;
        }
        return process.ExitCode;
    }
}
