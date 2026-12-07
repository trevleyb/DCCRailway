using Spectre.Console;
using Spectre.Console.Cli;

namespace DCCRailway.Cli.Commands;

public sealed class PluginsCommand : AsyncCommand<PluginsCommand.Settings> {
    public sealed class Settings : CommandSettings;

    public override Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken) {
        var env = (CliEnvironment)context.Data!;
        var plugins = env.CreatePluginRegistry().Plugins.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        if (plugins.Length == 0) {
            env.Console.MarkupLine($"[yellow]no plugins found in {Markup.Escape(env.PluginFolder)}[/]");
            return Task.FromResult(1);
        }

        var table = new Table().Border(TableBorder.Rounded).AddColumn("plugin").AddColumn("aliases").AddColumn("services");
        foreach (var p in plugins) {
            table.AddRow(Markup.Escape(p.Name), Markup.Escape(string.Join(", ", p.Aliases)),
                Markup.Escape(string.Join(", ", p.Services.Select(ServiceName))));
        }
        env.Console.Write(table);
        return Task.FromResult(0);
    }

    /// <summary><c>IThrottleService</c> → <c>throttle</c>.</summary>
    internal static string ServiceName(Type service) {
        var name = service.Name;
        if (name.Length > 1 && name[0] == 'I' && char.IsUpper(name[1])) name = name[1..];
        if (name.EndsWith("Service", StringComparison.Ordinal)) name = name[..^"Service".Length];
        return name.ToLowerInvariant();
    }
}
