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
    private readonly ComboBox _layoutBox = new() { PlaceholderText = "Choose a layout" };
    private readonly TextBlock _layoutNote = Look.Text("", 11.5, colour: Look.Faint);
    private bool _showingLayouts;
    private readonly TextBox _newName = new() { PlaceholderText = "The new layout's name, e.g. Chelsea and Balmain" };
    private readonly StackPanel _newRow = new();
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
        Width = 560;
        Height = 720;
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
        _startStop.MinWidth = 110;
        _startStop.FontSize = 15;
        _startStop.FontWeight = FontWeight.SemiBold;
        _open = Look.Button("Open in browser", () => _launch.OpenBrowser());
        _recheck = Look.Button("Check again", () => _ = CheckAsync());
        _settings = new SettingsPane(launch, this, saved: () => { ShowLayouts(); _ = CheckAsync(); });
        Background = Look.Page;

        // The top bar, as the web app's: the icon and name, the server's lamp and state, and Quit.
        var name = new TextBlock { Text = launch.Debug ? "DCCRailway · debug" : "DCCRailway", FontSize = 17, FontWeight = FontWeight.Bold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
        var brand = Look.Across(Logo(), name);
        brand.Spacing = 10;
        var quitButton = new Button { Content = "Quit", Foreground = Look.OnTopBar, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(10, 4), VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(quitButton, "Stop the server and close the launcher");
        quitButton.Click += (_, _) => _quit();
        var brandRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        brandRow.Children.Add(brand);
        Grid.SetColumn(quitButton, 1);
        brandRow.Children.Add(quitButton);
        _state.Foreground = Brushes.White;
        _where.Foreground = Look.OnTopBar;
        var stateRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 12, 0, 0) };
        _lamp.Margin = new Thickness(2, 0, 12, 0);
        stateRow.Children.Add(_lamp);
        var words = Look.Down(1, _state, _where);
        Grid.SetColumn(words, 1);
        stateRow.Children.Add(words);
        var topBar = new Border { Background = Look.TopBar, Padding = new Thickness(18, 14, 14, 16), Child = Look.Down(0, brandRow, stateRow) };
        DockPanel.SetDock(topBar, Dock.Top);

        // The layout to run, from the layouts folder (Settings), and the big Start.
        _layoutBox.HorizontalAlignment = HorizontalAlignment.Stretch;
        _layoutBox.SelectionChanged += (_, _) => LayoutChosen();
        var other = Look.Button("Other…", () => _ = ChooseOtherLayoutAsync());
        ToolTip.SetTip(other, "A layout folder somewhere else");
        var make = Look.Button("New…", () => ShowNewLayout(true));
        ToolTip.SetTip(make, "Make a new, empty layout in the layouts folder");
        var pick = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
        pick.Children.Add(_layoutBox);
        other.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(other, 1);
        pick.Children.Add(other);
        make.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(make, 2);
        pick.Children.Add(make);
        // A new layout: its name, then Make it (Enter) or Cancel (Escape).
        _newName.KeyDown += (_, e) => {
            if (e.Key == Avalonia.Input.Key.Enter) MakeLayout();
            else if (e.Key == Avalonia.Input.Key.Escape) ShowNewLayout(false);
        };
        var newRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
        newRow.Children.Add(_newName);
        var makeIt = Look.Button("Make it", MakeLayout, accent: true);
        makeIt.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(makeIt, 1);
        newRow.Children.Add(makeIt);
        var cancel = Look.Button("Cancel", () => ShowNewLayout(false));
        cancel.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(cancel, 2);
        newRow.Children.Add(cancel);
        _newRow.Children.Add(newRow);
        _newRow.IsVisible = false;
        _newRow.Margin = new Thickness(0, 8, 0, 0);
        var actions = Look.Across(_startStop, _open, _recheck);
        actions.Margin = new Thickness(0, 12, 0, 0);
        var layoutCard = Look.CardOf("Layout", Look.Down(4, pick, _newRow, _layoutNote, actions));
        layoutCard.Margin = new Thickness(14, 14, 14, 4);
        DockPanel.SetDock(layoutCard, Dock.Top);

        var status = new ScrollViewer {
            Content = Look.Down(10, Look.CardOf("Checks", _checks), Look.CardOf("Connections", _connections), Look.CardOf("Addresses", _addresses)),
            Padding = new Thickness(0, 6, 4, 10)
        };
        var logPane = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var logButtons = Look.Across(Look.Button("Copy", () => _ = CopyLogAsync()), Look.Button("Clear", ClearLog),
            Look.Button("Open the logs folder", OpenLogsFolder));
        logButtons.Margin = new Thickness(0, 8, 0, 0);
        DockPanel.SetDock(logButtons, Dock.Bottom);
        logPane.Children.Add(logButtons);
        logPane.Children.Add(new Border { Background = Look.Card, BorderBrush = Look.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Child = _log, ClipToBounds = true });
        _log.Background = Brushes.Transparent;
        _log.BorderThickness = new Thickness(0);

        foreach (var (tab, pane) in new (string, Control)[] { ("Status", status), ("Log", logPane), ("Settings", _settings) })
            _tabs.Items.Add(new TabItem { Header = tab, Content = pane, FontSize = 15, MinHeight = 36 });
        _tabs.Margin = new Thickness(14, 0, 14, 8);

        var body = new DockPanel();
        body.Children.Add(topBar);
        body.Children.Add(layoutCard);
        body.Children.Add(_tabs);
        Content = body;
        ShowLayouts();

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
        CheckFix.ChooseLayout when _layoutBox.ItemCount > 0 => Look.Button("Choose…", () => _layoutBox.IsDropDownOpen = true),
        CheckFix.ChooseLayout => Look.Button("New layout…", () => ShowNewLayout(true)),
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

    /// <summary>A layout in the drop-down: its name, with its folder's name when they differ.</summary>
    private sealed record LayoutChoice(string Folder, string Words) {
        public override string ToString() => Words;
    }

    /// <summary>Fills the drop-down from the layouts folder, with the chosen layout selected (added when it lies elsewhere).</summary>
    private void ShowLayouts() {
        _showingLayouts = true;
        try {
            var folder = _launch.LayoutsFolder;
            var choices = Layout.In(folder).Select(Choice).ToList();
            var chosen = _launch.Settings.Layout is { Length: > 0 } l ? Path.GetFullPath(l.TrimEnd('/', '\\')) : null;
            if (chosen is not null && Layout.IsLayout(chosen) && choices.All(c => !SameFolder(c.Folder, chosen))) {
                try { choices.Insert(0, Choice(Layout.Read(chosen))); } catch (InvalidDataException) { choices.Insert(0, new LayoutChoice(chosen, Path.GetFileName(chosen))); }
            }
            _layoutBox.ItemsSource = choices;
            _layoutBox.SelectedItem = choices.FirstOrDefault(c => chosen is not null && SameFolder(c.Folder, chosen));
            _layoutNote.Text = choices.Count == 0
                ? $"No layouts in {folder} yet. Choose its folder in Settings, use Other…, or the demo layout in Settings."
                : $"From {folder}";
        } finally {
            _showingLayouts = false;
        }
    }

    private static LayoutChoice Choice(Layout layout) {
        var folderName = Path.GetFileName(layout.Folder.TrimEnd('/', '\\'));
        return new LayoutChoice(layout.Folder, layout.Name is { Length: > 0 } n && !string.Equals(n, folderName, StringComparison.OrdinalIgnoreCase) ? $"{n}  ({folderName})" : folderName);
    }

    private static bool SameFolder(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('/', '\\'), Path.GetFullPath(b).TrimEnd('/', '\\'), OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    private void LayoutChosen() {
        if (_showingLayouts || _layoutBox.SelectedItem is not LayoutChoice choice) return;
        if (_launch.Settings.Layout is { } now && SameFolder(now, choice.Folder)) return;
        _launch.Save(_launch.Settings with { Layout = choice.Folder });
        _settings.Load();
        Refresh();
        _ = CheckAsync();
    }

    private void ShowNewLayout(bool show) {
        _newRow.IsVisible = show && !ServerIsUp;
        if (_newRow.IsVisible) {
            _newName.Text = "";
            _newName.Focus();
        }
    }

    private void MakeLayout() {
        try {
            var folder = _launch.NewLayout(_newName.Text ?? "");
            ShowNewLayout(false);
            _settings.Load();
            ShowLayouts();
            Refresh();
            _ = CheckAsync();
            _layoutNote.Text = $"Made {folder}. Start the server, then add its command station on the web app's Connections page.";
        } catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException) {
            _layoutNote.Text = ex.Message;
        }
    }

    private async Task ChooseOtherLayoutAsync() {
        if (await PickFolderAsync("Choose the layout folder", _launch.LayoutsFolder) is not { } folder) return;
        if (!Layout.IsLayout(folder)) {
            _layoutNote.Text = $"{folder} has no railway.json, so it is not a layout.";
            return;
        }
        _launch.Save(_launch.Settings with { Layout = folder });
        _settings.Load();
        ShowLayouts();
        Refresh();
        await CheckAsync();
    }

    /// <summary>The app's icon, small, for the top bar.</summary>
    private static Control Logo() {
        try {
            using var stream = Avalonia.Platform.AssetLoader.Open(new Uri("avares://dcc-launch/Assets/icon-256.png"));
            return new Image { Source = new Avalonia.Media.Imaging.Bitmap(stream), Width = 28, Height = 28, VerticalAlignment = VerticalAlignment.Center };
        } catch (Exception ex) when (ex is FileNotFoundException or IOException) {
            return new Panel();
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
            _connections.Children.Add(Look.Text(_launch.Settings.Token is not { Length: > 0 } ? "The server is not answering." : "The server is not answering, or refuses the token in Settings.", 12, colour: Look.Faint));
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
        var layout = _layoutBox.SelectedItem is LayoutChoice chosen ? chosen.Words
            : _launch.Settings.Layout is { Length: > 0 } l ? Path.GetFileName(l.TrimEnd('/', '\\')) : "no layout chosen";
        _where.Text = state == ServerState.Running || AlreadyRunning() ? $"{layout} · {_launch.Address}" : layout;
        _startStop.Content = ServerIsUp ? "Stop" : "Start";
        Look.Danger(_startStop, ServerIsUp);
        _layoutBox.IsEnabled = !ServerIsUp && !_busy;
        ToolTip.SetTip(_layoutBox, ServerIsUp ? "Stop the server to run another layout" : null);
        _startStop.IsEnabled = !_busy && state != ServerState.Stopping;
        _open.IsEnabled = state == ServerState.Running || AlreadyRunning();
        _addresses.Children.Clear();
        _addresses.Children.Add(Look.Text($"This computer: {_launch.Address}", 12));
        foreach (var ip in Launch.NetworkAddresses()) _addresses.Children.Add(Look.Text($"A phone or another computer on this network: http://{ip}:{_launch.Port}/", 12));
        if (_launch.Settings.Token is { Length: > 0 } token)
            _addresses.Children.Add(Look.Text($"Token: {token}. Open in browser gives it to this computer; a phone asks for it once (or use Connect a phone in the web app).", 12, colour: Look.Faint));
        else _addresses.Children.Add(Look.Text("No token: anyone on this network can use the railway. Set one in Settings.", 12, colour: Look.Amber));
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
