using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DCCRailway.Launcher.Core;
using DCCRailway.Launcher.Ui;

[assembly: AvaloniaTestApplication(typeof(DCCRailway.Launcher.Test.TestApp))]

namespace DCCRailway.Launcher.Test;

public static class TestApp {
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>The launcher window, drawn off screen. With <c>DCC_LAUNCHER_SHOTS</c> set to a folder, each tab is saved there as a picture.</summary>
public class WindowTests {
    private string _dir = null!;

    [SetUp]
    public void SetUp() => _dir = Directory.CreateTempSubdirectory("dcc-launch-win-").FullName;

    [TearDown]
    public void TearDown() => Directory.Delete(_dir, recursive: true);

    private static IEnumerable<string> Words(Window w) => w.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").Where(t => t.Length > 0);

    private static void Settle() {
        for (var i = 0; i < 5; i++) {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static void Shot(Window w, string name) {
        if (Environment.GetEnvironmentVariable("DCC_LAUNCHER_SHOTS") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        Settle();
        using var file = File.Create(Path.Combine(folder, name + ".png"));
#pragma warning disable CS0618 // the newer overload's options type is not needed for a test picture
        w.CaptureRenderedFrame()?.Save(file);
#pragma warning restore CS0618
    }

    [AvaloniaTest]
    public async Task With_no_layout_the_window_says_stopped_and_offers_to_choose_one() {
        await using var launch = new Launch(Path.Combine(_dir, "launcher.json"), AppContext.BaseDirectory, AppContext.BaseDirectory);
        var window = new MainWindow(launch, () => { });
        window.Show();
        await window.OpenedAsync();
        Settle();
        var words = Words(window).ToList();
        Assert.That(words, Does.Contain("Stopped").And.Contain("no layout chosen").And.Contain("No layout chosen yet."));
        var buttons = window.GetVisualDescendants().OfType<Button>().Select(b => b.Content as string).ToList();
        Assert.That(buttons, Does.Contain("Start").And.Contain("Choose…"));
        Shot(window, "launcher-status");
        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single();
        tabs.SelectedIndex = 2;
        Shot(window, "launcher-settings");
        tabs.SelectedIndex = 1;
        Shot(window, "launcher-log");
    }

    [AvaloniaTest]
    public async Task A_layout_with_a_practice_railway_passes_its_checks() {
        var layout = Path.Combine(_dir, "demo");
        Directory.CreateDirectory(layout);
        File.WriteAllText(Path.Combine(layout, "railway.json"), """{ "version": 1, "name": "Demo", "port": 8097 }""");
        File.WriteAllText(Path.Combine(layout, "connections.json"), """{ "version": 1, "items": [ { "id": "sim", "plugin": "Simulator" } ] }""");
        var settings = Path.Combine(_dir, "launcher.json");
        SettingsFile.Save(settings, new LauncherSettings { Layout = layout });
        await using var launch = new Launch(settings, AppContext.BaseDirectory, AppContext.BaseDirectory);
        var window = new MainWindow(launch, () => { });
        window.Show();
        await window.OpenedAsync();
        Settle();
        Assert.That(Words(window), Does.Contain("Demo, in " + layout).And.Contain("A practice railway: nothing to plug in."));
        Shot(window, "launcher-demo");
    }
}

/// <summary>User, 2026-12-27: the Settings tab could not be scrolled to what lies below the window's edge.</summary>
public class SettingsScrollTests {
    [AvaloniaTest]
    public async Task The_settings_scroll_when_the_window_is_shorter_than_them() {
        var dir = Directory.CreateTempSubdirectory("dcc-launch-scroll-").FullName;
        try {
            await using var launch = new Launch(Path.Combine(dir, "launcher.json"), AppContext.BaseDirectory, AppContext.BaseDirectory);
            var window = new MainWindow(launch, () => { }) { Width = 640, Height = 420 };
            window.Show();
            var tabs = window.GetVisualDescendants().OfType<TabControl>().Single();
            tabs.SelectedIndex = 2;
            for (var i = 0; i < 5; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            var pane = window.GetVisualDescendants().OfType<SettingsPane>().Single();
            Assert.Multiple(() => {
                Assert.That(pane.Extent.Height, Is.GreaterThan(pane.Viewport.Height), "more to see than fits");
                Assert.That(pane.Bounds.Bottom, Is.LessThanOrEqualTo(window.ClientSize.Height), "the pane ends inside the window");
            });
        } finally {
            Directory.Delete(dir, recursive: true);
        }
    }
}

/// <summary>User, 2026-12-27: with no layout, the window makes a new one.</summary>
public class NewLayoutWindowTests {
    [AvaloniaTest]
    public async Task New_makes_a_layout_from_its_name_and_chooses_it() {
        var dir = Directory.CreateTempSubdirectory("dcc-launch-newwin-").FullName;
        try {
            await using var launch = new Launch(Path.Combine(dir, "launcher.json"), AppContext.BaseDirectory, AppContext.BaseDirectory);
            launch.Save(launch.Settings with { Layouts = dir });
            var window = new MainWindow(launch, () => { });
            window.Show();
            await window.OpenedAsync();
            Button Find(string words) => window.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == words && b.IsEffectivelyVisible);
            Find("New…").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var name = window.GetVisualDescendants().OfType<TextBox>().First(t => t.PlaceholderText?.StartsWith("The new layout's name", StringComparison.Ordinal) == true);
            name.Text = "Test Track";
            Find("Make it").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var box = window.GetVisualDescendants().OfType<ComboBox>().Single();
            Assert.Multiple(() => {
                Assert.That(launch.Settings.Layout, Is.EqualTo(Path.Combine(dir, "test-track")));
                Assert.That(box.SelectedItem?.ToString(), Does.StartWith("Test Track"));
            });
        } finally {
            Directory.Delete(dir, recursive: true);
        }
    }
}
