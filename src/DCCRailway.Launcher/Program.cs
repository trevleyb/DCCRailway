using System.Runtime.InteropServices;
using Avalonia;
using DCCRailway.Launcher.Core;
using DCCRailway.Launcher.Ui;

namespace DCCRailway.Launcher;

internal static partial class Program {
    [STAThread]
    public static int Main(string[] given) {
        var (debug, args) = Cli.SplitDebug(given);
        var launch = new Launch(SettingsFile.DefaultPath, AppContext.BaseDirectory, Environment.CurrentDirectory) { Debug = debug };
        if (Cli.Wants(args)) {
            // On Windows the launcher is a window program, so a terminal's console must be joined to print; prompts are left out there.
            var interactive = !Console.IsInputRedirected;
            if (OperatingSystem.IsWindows()) {
                interactive = false;
                if (AttachConsole(-1)) {
                    Console.SetOut(new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true });
                    Console.SetError(new StreamWriter(Console.OpenStandardError()) { AutoFlush = true });
                }
            }
            if (launch.LoadProblem is { } problem) Console.Error.WriteLine($"note: {problem}; the defaults are in use");
            var code = Cli.RunAsync(args, launch, Console.Out, Console.In, interactive).GetAwaiter().GetResult();
            launch.DisposeAsync().AsTask().GetAwaiter().GetResult();
            return code;
        }
        App.Launch = launch;
        try {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        } finally {
            launch.DisposeAsync().AsTask().GetAwaiter().GetResult(); // a server still running stops with the launcher
        }
    }

    /// <summary>Also used by the designer.</summary>
    /// <remarks>On a Mac the launcher lives in the menu bar, as JetBrains Toolbox does: no Dock icon (user, 2026-12-27).</remarks>
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace()
        .With(new MacOSPlatformOptions { ShowInDock = false });

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(int processId);
}
