using System.ComponentModel;
using DCCRailway.Cli.Shell;
using DCCRailway.Client;
using Serilog;
using Serilog.Extensions.Logging;
using Spectre.Console;
using Spectre.Console.Cli;

namespace DCCRailway.Cli.Commands;

/// <summary>
/// <c>dcc connect &lt;url&gt; [--token &lt;t&gt;] [--script &lt;file&gt;]</c>: the prompt (or a script) against a running
/// <c>dcc-server</c>. The token comes from <c>--token</c>, else <c>DCC_TOKEN</c>; it is never printed.
/// </summary>
public sealed class ConnectCommand : AsyncCommand<ConnectCommand.Settings> {
    public const string TokenVariable = "DCC_TOKEN";

    public sealed class Settings : CommandSettings {
        [CommandArgument(0, "<url>")]
        [Description("The server, e.g. http://railpi (port 80, the server's default) or http://railpi:8080.")]
        public string Url { get; init; } = "";

        [CommandOption("--token <TOKEN>")]
        [Description("The server's token (default: the DCC_TOKEN environment variable).")]
        public string? Token { get; init; }

        [CommandOption("--script <FILE>")]
        [Description("Run the commands in this file, then exit (0 = every line succeeded, 1 = a line failed).")]
        public string? Script { get; init; }
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken) {
        var env = (CliEnvironment)context.Data!;
        var console = env.Console;

        if (!Uri.TryCreate(settings.Url, UriKind.Absolute, out var url) || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps)) {
            console.MarkupLine($"[red]error: '{Markup.Escape(settings.Url)}' is not an http:// or https:// address[/]");
            return 1;
        }
        if (settings.Script is { } script && !File.Exists(script)) {
            console.MarkupLine($"[red]error: no such script '{Markup.Escape(script)}'[/]");
            return 1;
        }
        var token = string.IsNullOrEmpty(settings.Token) ? Environment.GetEnvironmentVariable(TokenVariable) : settings.Token;

        console.MarkupLine($"[grey]log: {Markup.Escape(env.LogFile)}[/]");
        using var logs = new SerilogLoggerFactory(Log.Logger); // leaves Log.Logger open: Program closes it
        RailwayApiClient client;
        try {
            client = await RailwayApiClient.ConnectAsync(url, token, cancellationToken, logs.CreateLogger("RailwayApiClient"), clientName: "dcc");
        } catch (InvalidOperationException ex) {
            console.MarkupLine($"[red]error: {Markup.Escape(ex.Message)}[/]");
            return 1;
        }
        await using (client) {
            console.MarkupLine($"connected to [bold]{Markup.Escape(RailwayApiClient.Shown(url))}[/]");
            try {
                if (settings.Script is { } path) {
                    using var reader = File.OpenText(path);
                    return await new ShellRunner(client, console).RunScriptAsync(reader, cancellationToken);
                }
                return await RunCommand.InteractiveAsync(client, env, cancellationToken);
            } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
                console.WriteLine();
                console.MarkupLine("[yellow]interrupted[/]");
                return 130;
            }
        }
    }
}
