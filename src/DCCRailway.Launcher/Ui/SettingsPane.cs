using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using DCCRailway.Launcher.Core;

namespace DCCRailway.Launcher.Ui;

/// <summary>The Settings tab: edits <c>launcher.json</c>. Saved only by Save; a value that cannot be used is said beside Save.</summary>
internal sealed class SettingsPane : ScrollViewer {
    private readonly Launch _launch;
    private readonly MainWindow _window;
    private readonly Action _saved;

    private readonly TextBox _layout = new() { PlaceholderText = "The folder holding railway.json" };
    private readonly TextBox _port = new() { PlaceholderText = "The layout's own", Width = 200, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
    private readonly TextBox _token = new() { PasswordChar = '•', PlaceholderText = "None: the server is open to anyone on the network" };
    private readonly CheckBox _openBrowser = new() { Content = "Open the browser when the server starts" };
    private readonly CheckBox _startWith = new() { Content = "Start the server when the launcher opens" };
    private readonly TextBox _decoders = new() { PlaceholderText = "The usual JMRI places" };
    private readonly TextBox _server = new() { PlaceholderText = "Found automatically" };
    private readonly TextBox _webRoot = new() { PlaceholderText = "Found automatically" };
    private readonly TextBlock _said = Look.Text("", 12);

    /// <summary>Themed as a plain scroll viewer: Avalonia styles by exact type, and without this a subclass gets no
    /// template, so it drew its content cut off at the window's edge with nothing to scroll (user, 2026-12-27).</summary>
    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    public SettingsPane(Launch launch, MainWindow window, Action saved) {
        _launch = launch;
        _window = window;
        _saved = saved;
        Padding = new Thickness(4, 8, 12, 12);

        var demo = Look.Button("Use the demo layout", UseDemo);
        demo.IsVisible = launch.DemoSource() is not null;
        var show = new CheckBox { Content = "Show" };
        show.IsCheckedChanged += (_, _) => _token.RevealPassword = show.IsChecked == true;
        var advanced = new Expander {
            Header = "Advanced", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            Content = Look.Down(12,
                Look.Field("Server program", Look.WithButton(_server, Look.Button("Choose…", () => _ = PickFileAsync(_server))), "dcc-server, if not the one beside the launcher."),
                Look.Field("Web app folder", Look.WithButton(_webRoot, Look.Button("Choose…", () => _ = PickInto(_webRoot, "The web app's wwwroot folder"))), "The published web app (its wwwroot), if not the one beside the server."))
        };

        Content = Look.Down(16,
            Look.Field("Layout", Look.Down(6, Look.WithButton(_layout, Look.Button("Choose…", () => _ = PickInto(_layout, "Choose the layout folder"))), demo),
                "The server runs this layout. The demo is copied to railways/layout-demo in your home folder first: changes are saved to disk."),
            Look.Field("Port", _port, "The web app's address is http://this-computer:port/. Driver phones use the next port up."),
            Look.Field("Token", Look.Down(4, _token, show), "Set one and the web app and the dcc prompt must give it. Kept only in the launcher's settings."),
            Look.Down(6, _openBrowser, _startWith),
            Look.Field("JMRI decoder folder", Look.WithButton(_decoders, Look.Button("Choose…", () => _ = PickInto(_decoders, "JMRI's xml/decoders folder"))),
                "Your own JMRI install's xml/decoders, for decoder names on the Programming page."),
            advanced,
            Look.Across(Look.Button("Save", Save, accent: true), Look.Button("Open the settings file", () => Launch.Open(_launch.SettingsPath)), _said),
            Look.Text($"Kept in {launch.SettingsPath}", 11, colour: Look.Faint));
        Load();
    }

    /// <summary>Shows the saved settings.</summary>
    public void Load() {
        var s = _launch.Settings;
        _layout.Text = s.Layout ?? "";
        _port.Text = s.Port?.ToString(CultureInfo.InvariantCulture) ?? "";
        _token.Text = s.Token ?? "";
        _openBrowser.IsChecked = s.OpenBrowser;
        _startWith.IsChecked = s.StartWithLauncher;
        _decoders.Text = s.Decoders ?? "";
        _server.Text = s.Server ?? "";
        _webRoot.Text = s.WebRoot ?? "";
    }

    public void FocusLayout() => _layout.Focus();

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private void Save() {
        int? port = null;
        if (Blank(_port.Text) is { } p) {
            if (!int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n is < 1 or > 65535) {
                Say("The port is a number from 1 to 65535.", Look.Red);
                return;
            }
            port = n;
        }
        var layout = Blank(_layout.Text);
        if (layout is not null && !Layout.IsLayout(layout)) {
            Say(Directory.Exists(layout) ? "That folder has no railway.json, so it is not a layout." : "That layout folder is not there.", Look.Red);
            return;
        }
        if (_window.ServerIsUp) Say("Saved. Stop and start the server to use them.", Look.Amber);
        else Say("Saved.", Look.Green);
        _launch.Save(_launch.Settings with {
            Layout = layout is null ? null : Path.GetFullPath(layout), Port = port, Token = Blank(_token.Text),
            OpenBrowser = _openBrowser.IsChecked == true, StartWithLauncher = _startWith.IsChecked == true,
            Decoders = Blank(_decoders.Text), Server = Blank(_server.Text), WebRoot = Blank(_webRoot.Text)
        });
        _saved();
    }

    private void Say(string words, IBrush colour) {
        _said.Text = words;
        _said.Foreground = colour;
    }

    private void UseDemo() {
        try {
            _layout.Text = _launch.CopyDemo();
            Save();
        } catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException) {
            Say(ex.Message, Look.Red);
        }
    }

    private async Task PickInto(TextBox box, string title) {
        if (await _window.PickFolderAsync(title, Blank(box.Text)) is { } folder) box.Text = folder;
    }

    private async Task PickFileAsync(TextBox box) {
        var files = await _window.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions { Title = "Choose dcc-server", AllowMultiple = false });
        if (files.Count > 0 && Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(files[0]) is { } path) box.Text = path;
    }
}
