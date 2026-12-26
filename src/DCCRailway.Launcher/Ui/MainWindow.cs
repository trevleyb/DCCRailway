using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DCCRailway.Launcher.Core;

namespace DCCRailway.Launcher.Ui;

/// <summary>
/// The launcher window: the server's state with Start/Stop and Open in browser at the top; then Status (the checks, with a
/// button for what the launcher can fix, and each connection once the server runs), Log, and Settings.
/// </summary>
internal sealed class MainWindow : Window {
    private readonly Launch _launch;
    private readonly Action _quit;

    private readonly Avalonia.Controls.Shapes.Ellipse _lamp = Look.Lamp(Look.Grey, 14);
    private readonly TextBlock _state = Look.Text("Stopped", 17, FontWeight.SemiBold);
    private readonly TextBlock _where = Look.Text("", 12, colour: Look.Faint);
    private readonly Button _startStop;
    private readonly Button _open;
    private readonly Button _recheck;
    private readonly StackPanel _checks = new() { Spacing = 2 };
    private readonly StackPanel _connections = new() { Spacing = 2 };
    private readonly StackPanel _addresses = new() { Spacing = 2 };
    private readonly TextBox _log = new() {
        IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, FontFamily = Look.Mono, FontSize = 11,
        VerticalAlignment = VerticalAlignment.Stretch
    };
    private readonly TabControl _tabs = new();
    private readonly SettingsPane _settings;

    private readonly StringBuilder _pending = new();
    private readonly Lock _pendingGate = new();
    private readonly DispatcherTimer _flush = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool _busy;
    private IReadOnlyList<Check> _lastChecks = [];

    public MainWindow(Launch launch, Action quit) {
        _launch = launch;
        _quit = quit;
        Title = launch.Debug ? "DCCRailway (debug)" : "DCCRailway";
        Width = 600;
        Height = 660;
        MinWidth = 460;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        try {
            using var icon = Avalonia.Platform.AssetLoader.Open(new Uri("avares://dcc-launch/Assets/icon-256.png"));
            Icon = new WindowIcon(icon);
        } catch (Exception ex) when (ex is FileNotFoundException or IOException) {
            // no icon: the window still works
        }

        _startStop = Look.Button("Start", () => _ = StartStopAsync(), accent: true);
        _open = Look.Button("Open in browser", () => _launch.OpenBrowser());
        _recheck = Look.Button("Check again", () => _ = CheckAsync());
        _settings = new SettingsPane(launch, this, saved: () => _ = CheckAsync());

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 0, 0, 10) };
        _lamp.Margin = new Thickness(2, 0, 12, 0);
        header.Children.Add(_lamp);
        var words = Look.Down(2, _state, _where);
        Grid.SetColumn(words, 1);
        header.Children.Add(words);

        var status = new ScrollViewer {
            Content = Look.Down(0, Look.Heading("CHECKS"), _checks, Look.Heading("CONNECTIONS"), _connections, Look.Heading("ADDRESSES"), _addresses),
            Padding = new Thickness(4, 0, 12, 8)
        };
        var logPane = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var logButtons = Look.Across(Look.Button("Copy", () => _ = CopyLogAsync()), Look.Button("Clear", ClearLog),
            Look.Button("Open the logs folder", OpenLogsFolder));
        logButtons.Margin = new Thickness(0, 8, 0, 0);
        DockPanel.SetDock(logButtons, Dock.Bottom);
        logPane.Children.Add(logButtons);
        logPane.Children.Add(_log);

        foreach (var (name, pane) in new (string, Control)[] { ("Status", status), ("Log", logPane), ("Settings", _settings) })
            _tabs.Items.Add(new TabItem { Header = name, Content = pane, FontSize = 15, MinHeight = 36 });

        var body = new DockPanel { Margin = new Thickness(18, 16, 18, 12) };
        var top = Look.Down(10, header, Look.Across(_startStop, _open, _recheck));
        top.Margin = new Thickness(0, 0, 0, 6);
        DockPanel.SetDock(top, Dock.Top);
        body.Children.Add(top);
        body.Children.Add(_tabs);
        Content = body;

        foreach (var line in launch.Server.Log) _pending.AppendLine(line);
        launch.Server.Line += AddLine;
        launch.Server.Changed += _ => Dispatcher.UIThread.Post(Refresh);
        _flush.Tick += (_, _) => Flush();
        _flush.Start();
        _poll.Tick += (_, _) => _ = PollAsync();
        Refresh();
        if (launch.LoadProblem is { } problem) AddLine($"The settings could not be read, so the defaults are in use: {problem}");
    }

    /// <summary>Runs the checks, then starts the server if the settings say so and nothing stops it.</summary>
    public async Task OpenedAsync() {
        await CheckAsync();
        if (_launch.Settings.StartWithLauncher && _lastChecks.All(c => c.State != CheckState.Problem) && !AlreadyRunning()) await StartAsync();
    }

    public bool ServerIsUp => _launch.Server.State is ServerState.Starting or ServerState.Running or ServerState.Stopping;

    public async Task StartStopAsync() {
        if (ServerIsUp) await StopAsync();
        else await StartAsync();
    }

    private bool AlreadyRunning() => _lastChecks.Any(c => c is { Name: "Port", State: CheckState.Warning });

    private async Task StartAsync() {
        if (_busy) return;
        await CheckAsync();
        if (AlreadyRunning()) {
            _launch.OpenBrowser();
            return;
        }
        if (_lastChecks.Any(c => c.State == CheckState.Problem)) {
            _tabs.SelectedIndex = 0;
            return;
        }
        _busy = true;
        Refresh();
        try {
            var answered = await _launch.StartAsync();
            if (!answered) {
                AddLine(_launch.Server.State == ServerState.Exited ? "The server stopped as it started: see above." : "The server did not answer in time.");
                if (_launch.Server.State == ServerState.Starting) await _launch.StopAsync();
                _tabs.SelectedIndex = 1;
            } else {
                _poll.Start();
                await PollAsync();
            }
        } catch (InvalidOperationException ex) {
            AddLine(ex.Message);
            _tabs.SelectedIndex = 1;
        } finally {
            _busy = false;
            Refresh();
        }
    }

    public async Task StopAsync() {
        _poll.Stop();
        await _launch.StopAsync();
        _connections.Children.Clear();
        Refresh();
    }

    private async Task CheckAsync() {
        _recheck.IsEnabled = false;
        try {
            _lastChecks = await _launch.CheckAsync();
            ShowChecks();
        } finally {
            _recheck.IsEnabled = true;
            Refresh();
        }
    }

    private void ShowChecks() {
        _checks.Children.Clear();
        foreach (var c in _lastChecks) _checks.Children.Add(Look.LampRow(Look.Of(c.State), c.Name, c.Detail, FixButton(c)));
        if (!ServerIsUp) ShowPlannedConnections();
    }

    private Button? FixButton(Check c) => c.Fix switch {
        CheckFix.Build when _launch.Install.Repo is not null => Look.Button("Build", () => _ = BuildAsync()),
        CheckFix.ChooseLayout => Look.Button("Choose…", () => { _tabs.SelectedIndex = 2; _settings.FocusLayout(); }),
        CheckFix.ChoosePort when c.FreePort is { } free => Look.Button($"Use {free}", () => {
            _launch.Save(_launch.Settings with { Port = free });
            _settings.Load();
            _ = CheckAsync();
        }),
        _ => null
    };

    private async Task BuildAsync() {
        if (_busy) return;
        _busy = true;
        Refresh();
        _tabs.SelectedIndex = 1;
        try {
            await _launch.BuildAsync(AddLine);
        } finally {
            _busy = false;
            await CheckAsync();
        }
    }

    private void ShowPlannedConnections() {
        _connections.Children.Clear();
        _connections.Children.Add(Look.Text("Shown when the server is running.", 12, colour: Look.Faint));
    }

    private async Task PollAsync() {
        if (_launch.Server.State != ServerState.Running) return;
        var status = await _launch.StatusAsync();
        _connections.Children.Clear();
        if (status is null) {
            _connections.Children.Add(Look.Text(_launch.Settings.Token is null ? "The server is not answering." : "The server is not answering, or refuses the token in Settings.", 12, colour: Look.Faint));
            return;
        }
        if (status.Connections.Count == 0) _connections.Children.Add(Look.Text("No connections in this layout.", 12, colour: Look.Faint));
        foreach (var c in status.Connections) {
            var state = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(c.State);
            var power = c.Power switch { true => "track power on", false => "track power off", _ => "track power not known" };
            _connections.Children.Add(Look.LampRow(Look.OfConnection(c.State), $"{c.Id} · {c.Plugin}", $"{state}, {power}{(c.Reason is { Length: > 0 } r ? ". " + r : "")}"));
        }
        if (status.Layout is { Length: > 0 } name) _where.Text = $"{name} · {_launch.Address}";
    }

    /// <summary>Puts the window's words and buttons in step with the server.</summary>
    private void Refresh() {
        var state = _launch.Server.State;
        _lamp.Fill = AlreadyRunning() && !ServerIsUp ? Look.Green : Look.Of(state);
        _state.Text = state switch {
            ServerState.Starting => "Starting…",
            ServerState.Running => "Running",
            ServerState.Stopping => "Stopping…",
            ServerState.Exited => "Stopped by itself",
            _ when AlreadyRunning() => "Running (started elsewhere)",
            _ when _busy => "Working…",
            _ => "Stopped"
        };
        var layout = _launch.Settings.Layout is { Length: > 0 } l ? Path.GetFileName(l.TrimEnd('/', '\\')) : "no layout chosen";
        _where.Text = state == ServerState.Running || AlreadyRunning() ? $"{layout} · {_launch.Address}" : layout;
        _startStop.Content = ServerIsUp ? "Stop" : "Start";
        _startStop.IsEnabled = !_busy && state != ServerState.Stopping;
        _open.IsEnabled = state == ServerState.Running || AlreadyRunning();
        _addresses.Children.Clear();
        _addresses.Children.Add(Look.Text($"This computer: {_launch.Address}", 12));
        foreach (var ip in Launch.NetworkAddresses()) _addresses.Children.Add(Look.Text($"A phone or another computer on this network: http://{ip}:{_launch.Port}/", 12));
        if (_launch.Settings.Token is null) _addresses.Children.Add(Look.Text("No token is set: anyone on this network can use the railway.", 12, colour: Look.Faint));
        StateChanged?.Invoke();
    }

    /// <summary>Raised when the server's state may have changed (the tray menu follows it).</summary>
    public event Action? StateChanged;

    private void AddLine(string line) {
        lock (_pendingGate) _pending.AppendLine(line);
    }

    private void Flush() {
        string add;
        lock (_pendingGate) {
            if (_pending.Length == 0) return;
            add = _pending.ToString();
            _pending.Clear();
        }
        var text = (_log.Text ?? "") + add;
        const int keep = 200_000; // characters: about the server's last 2,000 lines
        if (text.Length > keep) text = text[(text.IndexOf('\n', text.Length - keep) + 1)..];
        _log.Text = text;
        _log.CaretIndex = text.Length;
    }

    private void ClearLog() {
        _launch.Server.ClearLog();
        _log.Text = "";
    }

    private async Task CopyLogAsync() {
        if (Clipboard is { } clipboard) await clipboard.SetTextAsync(_log.Text ?? "");
    }

    private void OpenLogsFolder() {
        // The server writes its logs beside the layout folder (logs/), as it always has.
        if (_launch.Settings.Layout is { Length: > 0 } layout) {
            var logs = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(layout.TrimEnd('/', '\\')))!, "logs");
            if (Directory.Exists(logs)) Launch.Open(logs);
            else AddLine($"There are no logs yet ({logs}).");
        }
    }

    public async Task<string?> PickFolderAsync(string title, string? start) {
        var options = new FolderPickerOpenOptions { Title = title, AllowMultiple = false };
        if (start is { Length: > 0 } && Directory.Exists(start)) options.SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(start);
        var folders = await StorageProvider.OpenFolderPickerAsync(options);
        return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
    }

    protected override void OnClosing(WindowClosingEventArgs e) {
        // With the server running, closing the window keeps it running, in the menu bar or the tray; else it quits.
        if (ServerIsUp && !e.IsProgrammatic) {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnClosing(e);
        if (!e.Cancel && !ServerIsUp) _quit();
    }
}
