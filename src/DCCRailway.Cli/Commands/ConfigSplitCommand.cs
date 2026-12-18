using System.ComponentModel;
using DCCRailway.Service.Config;
using Spectre.Console;
using Spectre.Console.Cli;

namespace DCCRailway.Cli.Commands;

public sealed class ConfigSplitCommand : AsyncCommand<ConfigSplitCommand.Settings> {
    public sealed class Settings : CommandSettings {
        [CommandArgument(0, "<file>")]
        [Description("Single-file config JSON.")]
        public string File { get; init; } = "";

        [CommandArgument(1, "<folder>")]
        [Description("Config folder to create; must be missing or empty.")]
        public string Folder { get; init; } = "";
    }

    public override Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken) {
        var console = ((CliEnvironment)context.Data!).Console;
        if (Directory.Exists(settings.File)) return Fail(console, $"'{settings.File}' is a folder; split takes a single config file.");
        if (!CliConfig.TryLoad(settings.File, console, out var config)) return Task.FromResult(1);
        if (Directory.Exists(settings.Folder) && Directory.EnumerateFileSystemEntries(settings.Folder).Any()) {
            return Fail(console, $"folder '{settings.Folder}' is not empty.");
        }

        // Resolve the rule books first, so nothing is written when one is missing or two would share a file name (any
        // case: some file systems ignore it). A folder loads only rules/*.rules, so a book under another name gets that ending.
        var books = new Dictionary<string, (string Book, string Source)>(StringComparer.OrdinalIgnoreCase);
        foreach (var book in config.RuleBooks) {
            var source = Path.GetFullPath(book, config.BaseDirectory);
            if (!File.Exists(source)) return Fail(console, $"rule book '{book}' not found at '{source}'.");
            var name = Path.GetExtension(source) == ".rules" ? Path.GetFileName(source) : $"{Path.GetFileNameWithoutExtension(source)}.rules";
            if (!books.TryAdd(name, (book, source))) {
                return Fail(console, $"rule books '{books[name].Book}' and '{book}' would both be written as '{ConfigKinds.RulesFolder}/{name}'; rename one.");
            }
        }

        Directory.CreateDirectory(settings.Folder);
        foreach (var (name, content) in ConfigFolder.Serialise(config)) {
            var path = Path.Combine(settings.Folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!); // a panel's file is in panels/
            File.WriteAllText(path, content);
        }
        if (books.Count > 0) {
            var rules = Path.Combine(settings.Folder, ConfigKinds.RulesFolder);
            Directory.CreateDirectory(rules);
            foreach (var (name, (_, source)) in books) File.Copy(source, Path.Combine(rules, name));
        }
        console.MarkupLine($"[green]wrote config folder '{Markup.Escape(settings.Folder)}'[/]");
        return Task.FromResult(0);
    }

    private static Task<int> Fail(IAnsiConsole console, string message) {
        console.MarkupLine($"[red]error: {Markup.Escape(message)}[/]");
        return Task.FromResult(1);
    }
}
