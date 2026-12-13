using System.ComponentModel;
using DCCRailway.Cli.Control;
using DCCRailway.Cli.Shell;
using DCCRailway.Client;
using DCCRailway.Service;
using DCCRailway.Service.Config;
using Spectre.Console;
using Spectre.Console.Cli;

namespace DCCRailway.Cli.Commands;

public sealed class RunCommand : AsyncCommand<RunCommand.Settings> {
    public sealed class Settings : CommandSettings {
        [CommandArgument(0, "<file>")]
        [Description("Config JSON file.")]
        public string File { get; init; } = "";

        [CommandOption("--script <FILE>")]
        [Description("Run the commands in this file, then exit (0 = every line succeeded, 1 = a line failed).")]
        public string? Script { get; init; }

        [CommandOption("--log-console")]
        [Description("Also write the log to the console (stderr). The log always goes to logs/dcc-<date>.log.")]
        public bool LogConsole { get; init; }
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken) {
        var env = (CliEnvironment)context.Data!;
        var console = env.Console;

        if (!CliConfig.TryLoad(settings.File, console, out var config)) return 1;
        if (settings.Script is { } script && !File.Exists(script)) {
            console.MarkupLine($"[red]error: no such script '{Markup.Escape(script)}'[/]");
            return 1;
        }
        var plugins = env.CreatePluginRegistry();
        var check = ConfigValidator.Check(config, plugins);
        foreach (var w in check.Warnings) console.MarkupLine($"[yellow]warning: {Markup.Escape(w)}[/]");
        if (check.Errors.Count > 0) {
            foreach (var p in check.Errors) console.MarkupLine($"[red]error: {Markup.Escape(p)}[/]");
            console.MarkupLine("[red]fix the config (see 'dcc config check') and try again[/]");
            return 1;
        }

        console.MarkupLine($"[grey]log: {Markup.Escape(env.LogFile)}[/]");
        ConfigStore? store = null;
        try {
            store = await ConfigStore.OpenAsync(settings.File, plugins, env.Logger, ct: cancellationToken);
            foreach (var c in store.Config.Connections) {
                var reason = store.Service.State.ConnectionReason(c.Name);
                console.MarkupLine($"connection [bold]{Markup.Escape(c.Name)}[/] ({Markup.Escape(c.Plugin)}): " +
                                   $"{store.Service.State.Connection(c.Name).ToString().ToLowerInvariant()}" +
                                   (reason is null ? "" : $": {Markup.Escape(reason)}"));
            }

            await using var control = new InProcessControl(store);
            if (settings.Script is { } path) {
                using var reader = File.OpenText(path);
                return await new ShellRunner(control, console).RunScriptAsync(reader, cancellationToken);
            }
            return await InteractiveAsync(control, env, cancellationToken);
        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            console.WriteLine();
            console.MarkupLine("[yellow]interrupted[/]");
            return 130;
        } finally {
            if (store is not null) {
                console.MarkupLine("[grey]stopping…[/]");
                // The store's current service: a restart may have replaced the one it started with.
                await store.Service.StopAsync(CancellationToken.None);
                await store.DisposeAsync();
            }
        }
    }

    /// <summary>The interactive prompt, with the event feed, until <c>quit</c> or end of input (shared with <c>connect</c>).</summary>
    internal static async Task<int> InteractiveAsync(IRailwayControl control, CliEnvironment env, CancellationToken ct) {
        var console = env.Console;
        var runner = new ShellRunner(control, console, async c => await env.Input.ReadLineAsync(c));
        console.MarkupLine("type [bold]help[/] for commands, [bold]watch[/] for every event, [bold]quit[/] to exit");
        // Connection, command-failure, block and signal events print as they happen while the prompt runs.
        using var feedStop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var feed = runner.RunEventFeedAsync(feedStop.Token);
        try {
            while (true) {
                // Through the runner, so the prompt and echo don't interleave with a feed line.
                runner.Write(c => c.Markup("[bold blue]dcc>[/] "));
                var line = await env.Input.ReadLineAsync(ct);
                if (line is null) {
                    runner.Write(c => c.WriteLine());
                    return 0; // end of input
                }
                if (env.EchoInput) runner.Write(c => c.WriteLine(line));
                if (!await runner.ExecuteAsync(line, ct)) return 0;
            }
        } finally {
            await feedStop.CancelAsync();
            await feed;
        }
    }
}
