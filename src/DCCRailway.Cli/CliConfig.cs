using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using DCCRailway.Service.Config;
using Spectre.Console;

namespace DCCRailway.Cli;

internal static class CliConfig {
    /// <summary>Loads a config file, printing <c>error: …</c> (no stack trace) when it is missing or not valid JSON.</summary>
    public static bool TryLoad(string path, IAnsiConsole console, [NotNullWhen(true)] out RailwayConfig? config) {
        config = null;
        if (!File.Exists(path) && !Directory.Exists(path)) {
            console.MarkupLine($"[red]error: no such file or folder '{Markup.Escape(path)}'[/]");
            return false;
        }
        try {
            config = ConfigLoader.Load(path);
            return true;
        } catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException or FormatException) {
            console.MarkupLine($"[red]error: cannot read '{Markup.Escape(path)}': {Markup.Escape(ex.Message)}[/]");
            return false;
        }
    }
}
