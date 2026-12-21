using System.ComponentModel;
using DCCRailway.Service.Config;
using Spectre.Console;
using Spectre.Console.Cli;

namespace DCCRailway.Cli.Commands;

public sealed class ConfigCheckCommand : AsyncCommand<ConfigCheckCommand.Settings> {
    public sealed class Settings : CommandSettings {
        [CommandArgument(0, "<file>")]
        [Description("Config JSON file.")]
        public string File { get; init; } = "";
    }

    public override Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken) {
        var env = (CliEnvironment)context.Data!;
        var console = env.Console;

        if (!CliConfig.TryLoad(settings.File, console, out var config)) return Task.FromResult(1);
        var check = ConfigValidator.Check(config, env.CreatePluginRegistry());
        var problems = check.Errors;

        var connections = new Table().Border(TableBorder.Rounded).Title("connections")
                                     .AddColumn("name").AddColumn("plugin").AddColumn("settings");
        var registry = env.CreatePluginRegistry();
        foreach (var c in config.Connections) {
            string summary;
            try {
                summary = registry.Settings(c)?.Summary ?? "";
            } catch (Exception ex) when (ex is FormatException or ArgumentException) {
                summary = "(settings not readable)";
            }
            connections.AddRow(Markup.Escape(c.Name), Markup.Escape(c.Plugin), Markup.Escape(summary));
        }
        console.Write(connections);
        if (config.DefaultThrottleConnection is { } d) console.WriteLine($"default throttle connection: {d}");
        if (config.RuleBooks.Count > 0) console.WriteLine($"rule books: {string.Join(", ", config.RuleBooks)}");

        var entities = new Table().Border(TableBorder.Rounded).Title("entities")
                                  .AddColumn("kind").AddColumn("id").AddColumn("connection").AddColumn("where");
        void Add(string kind, string id, string? connection, string where) =>
            entities.AddRow(Markup.Escape(kind), Markup.Escape(id), Markup.Escape(connection ?? ""), Markup.Escape(where));
        foreach (var l in config.Locos) Add("loco", l.Id, l.Connection ?? config.DefaultThrottleConnection, $"address {l.Address}");
        foreach (var t in config.Turnouts) Add("turnout", t.Id, t.Connection, $"address {t.Address}");
        foreach (var l in config.Lights) Add("light", l.Id, l.Connection, $"address {l.Address}{(l.Invert ? " (inverted)" : "")}");
        foreach (var s in config.Sensors) Add("sensor", s.Id, s.Connection, s.Aiu is { } aiu ? $"aiu {aiu} ({s.Kind})" : $"number {s.Number} ({s.Kind})");
        foreach (var b in config.Blocks) Add("block", b.Id, null, $"sensors {string.Join(", ", b.Sensors)}");
        foreach (var m in config.Signals) {
            Add("signal", m.Id, string.Join(", ", m.Heads.Select(h => h.Connection).Distinct()),
                $"system {m.System}; heads {string.Join(", ", m.Heads.Select(h => $"{h.Name} ({h.Driver})"))}"
                + (m.Rules is { } rules && rules.TryGetValue(MastConfig.PatternKey, out var pattern) ? $"; pattern {pattern}" : ""));
        }
        console.Write(entities);

        // Rule-book findings already read "file:line:col: warning: ..."; print them as they are.
        foreach (var w in check.Warnings) {
            console.MarkupLine($"[yellow]{Markup.Escape(w.Contains(": warning: ", StringComparison.Ordinal) ? w : $"warning: {w}")}[/]");
        }
        if (problems.Count == 0) {
            console.MarkupLine(check.Warnings.Count == 0 ? "[green]config OK[/]" : $"[green]config OK[/] [yellow]({check.Warnings.Count} warning(s))[/]");
            return Task.FromResult(0);
        }
        console.MarkupLine($"[red]{problems.Count} problem(s):[/]");
        foreach (var p in problems) console.MarkupLine($"[red]  {Markup.Escape(p)}[/]");
        return Task.FromResult(1);
    }
}
