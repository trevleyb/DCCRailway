using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using DCCRailway.Launcher.Core;

namespace DCCRailway.Launcher.Ui;

/// <summary>
/// The launcher as a desktop app: its window, and an icon in the Mac menu bar or the Windows tray with Start/Stop, Open in browser,
/// Show the launcher and Quit. The app keeps running while the server does; Quit (and the system's own quit) stops the server first.
/// </summary>
internal sealed class App : Application {
    /// <summary>Set by <see cref="Program"/> before the app starts.</summary>
    public static Launch Launch { get; set; } = null!;

    private MainWindow? _window;
    private NativeMenuItem? _startStop;
    private bool _quitting;

    public override void Initialize() {
        Name = "DCCRailway";
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted() {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _window = new MainWindow(Launch, () => _ = QuitAsync(desktop));
            desktop.MainWindow = _window;
            desktop.ShutdownRequested += (_, e) => {
                // Cmd-Q, log out, shut down: stop the server cleanly first.
                if (_quitting || !_window.ServerIsUp) return;
                e.Cancel = true;
                _ = QuitAsync(desktop);
            };
            Tray(desktop);
            _window.StateChanged += FollowServer;
            _window.Show();
            Dispatcher.UIThread.Post(() => _ = _window.OpenedAsync());
        }
        base.OnFrameworkInitializationCompleted();
    }

    private void Tray(IClassicDesktopStyleApplicationLifetime desktop) {
        WindowIcon? icon = null;
        try {
            using var stream = AssetLoader.Open(new Uri("avares://dcc-launch/Assets/tray-64.png"));
            icon = new WindowIcon(stream);
        } catch (Exception ex) when (ex is FileNotFoundException or IOException) {
            return; // no tray icon: the window still works
        }
        var open = new NativeMenuItem("Open in browser");
        open.Click += (_, _) => Launch.OpenBrowser();
        _startStop = new NativeMenuItem("Start the server");
        _startStop.Click += (_, _) => _ = _window!.StartStopAsync();
        var show = new NativeMenuItem("Show the launcher");
        show.Click += (_, _) => ShowWindow();
        var quit = new NativeMenuItem("Quit");
        quit.Click += (_, _) => _ = QuitAsync(desktop);
        var menu = new NativeMenu();
        foreach (var item in new NativeMenuItemBase[] { open, _startStop, show, new NativeMenuItemSeparator(), quit }) menu.Items.Add(item);
        var tray = new TrayIcon { Icon = icon, ToolTipText = "DCCRailway", Menu = menu };
        tray.Clicked += (_, _) => ShowWindow();
        TrayIcon.SetIcons(this, [tray]);
    }

    private void FollowServer() {
        if (_startStop is not null) _startStop.Header = _window!.ServerIsUp ? "Stop the server" : "Start the server";
    }

    private void ShowWindow() {
        _window!.Show();
        _window.Activate();
    }

    private async Task QuitAsync(IClassicDesktopStyleApplicationLifetime desktop) {
        if (_quitting) return;
        _quitting = true;
        await _window!.StopAsync();
        desktop.Shutdown();
    }
}
