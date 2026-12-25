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
