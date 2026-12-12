using System.Text.Json;
using DCCRailway.Cli.Control;
using DCCRailway.Cli.Shell;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using Serilog.Core;
using Spectre.Console;
using Spectre.Console.Testing;

namespace DCCRailway.Server.Test;

/// <summary><c>dcc connect</c>: the shell through <see cref="RailwayApiClient"/> against a running server.</summary>
[TestFixture]
public sealed class RemoteShellTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Every kind of shell command on <c>layout-demo</c>, and the errors each kind can give. Each line runs on its own (a failing
    /// line prints its error and the next runs).
    /// </summary>
    private static readonly string[] Script = [
        "help",
        "status",
        "power off",
        "power on sim",
        "loco gp9 speed 40 fwd",
        "loco gp9 fn bell on",
        "loco switcher speed 12 rev",
        "loco switcher stop",
        "loco nope speed 10",
        "roster",
        "roster gp9",
        "roster nope",
        "turnout t1 thrown",
        "turnout nope thrown",
        "routes",
        "route A-to-C",
        "route A-to-C set",
        "route A-to-B set",
        "route nope",
        "route nope set",
        "light sim:7 on",
        "signals",
        "why before-A",
        "why nope",
        "signal before-A Approach",
        "signal before-A Nope",
        "signals",
        "signal before-A release",
        "signal sim:200 aspect 3",
        "rules table demo block-signal",
        "rules table demo nope",
        "sim block A occupied",
        "sim sensor C-occ on",
        "sim sensor 1:9 on",
        "sim sensor 1:9 on simB",
        "sim block nope occupied",
        "sim fault nope",
        "blocks",
        "sensors",
        "status",
        """add turnout {"id":"t9","connection":"sim","address":9}""",
        """add turnout {"id":"t1","connection":"sim","address":1}""",
        """update turnout t9 {"id":"t9","connection":"sim","address":10,"startup":"thrown"}""",
        "rename turnout t9 t10",
        "remove turnout nope",
        "reset turnouts",
        "status",
        "remove turnout t10",
        "rename block A A1",
        "why before-A",
        "config save",
        "restart",
        "status",
        "estop",
        "estop --power",
        "status",
    ];

    [Test]
    public async Task Script_PrintsTheSame_InProcessAndRemote() {
        var local = await RunInProcessAsync();
        var remote = await RunRemoteAsync();

        Assert.That(local.Count(l => l.StartsWith("error: ", StringComparison.Ordinal)), Is.GreaterThan(5), "the error lines ran");
        Assert.That(remote, Is.EqualTo(local), string.Join("\n", Diff(local, remote)));
    }

    /// <summary>The script on a fresh copy of layout-demo in this process.</summary>
    private static async Task<List<string>> RunInProcessAsync() {
        var root = ServerFixture.NewRoot();
        try {
            var folder = ServerFixture.CopySample(root);
            var plugins = new ConnectionPluginRegistry(Logger.None);
            plugins.ScanFolder(AppContext.BaseDirectory);
            var store = await ConfigStore.OpenAsync(folder, plugins, Logger.None).WaitAsync(Wait);
            try {
                await using var control = new InProcessControl(store);
                return await RunLinesAsync(control, () => store.Service.WhenSignalsIdleAsync());
            } finally {
                await store.Service.StopAsync(CancellationToken.None);
                await store.DisposeAsync();
            }
        } finally {
            Directory.Delete(root, true);
        }
    }

    /// <summary>The script through a client of a server on another fresh copy of layout-demo.</summary>
    private static async Task<List<string>> RunRemoteAsync() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);
        return await RunLinesAsync(client, async () => {
            await server.Store.Service.WhenSignalsIdleAsync();
            await client.CatchUpAsync(CancellationToken.None); // the signals' events reach the mirror
        });
    }

    /// <summary>
    /// Runs each line, echoed, after the signals have settled: the rule engine works in the background in both, so without
    /// it a mast's aspect could print before or after it changed.
    /// </summary>
    private static async Task<List<string>> RunLinesAsync(IRailwayControl control, Func<Task> settle) {
        var console = new TestConsole();
        console.Profile.Width = 200;
        var runner = new ShellRunner(control, console);
        foreach (var line in Script) {
            await settle().WaitAsync(Wait);
            console.WriteLine($"> {line}");
            Assert.That(await runner.ExecuteAsync(line, CancellationToken.None).WaitAsync(Wait), Is.True);
        }
        return console.Output.Split('\n').Select(l => l.TrimEnd()).ToList();
    }

    private static IEnumerable<string> Diff(IReadOnlyList<string> local, IReadOnlyList<string> remote) {
        for (var i = 0; i < Math.Max(local.Count, remote.Count); i++) {
            var a = i < local.Count ? local[i] : "<none>";
            var b = i < remote.Count ? remote[i] : "<none>";
            if (a != b) yield return $"line {i + 1}:\n  dcc run:     {a}\n  dcc connect: {b}";
        }
    }

    [Test]
    public async Task EditByOneClient_ShowsInOther() {
        await using var server = await ServerFixture.StartAsync();
        await using var editor = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);
        await using var viewer = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);
        using var stop = new CancellationTokenSource(Wait);
        var changed = FirstAsync(viewer, e => e is ConfigChanged, stop.Token);

        var result = await editor.EditAsync([new ConfigEdit.Add(ConfigKind.Turnouts, Item("""{"id":"t9","connection":"sim","address":9}"""))],
            CancellationToken.None).WaitAsync(Wait);
        Assert.That(result.Applied, Is.True, string.Join("; ", result.Errors));
        await changed;

        Assert.That(viewer.Config.Turnouts.Select(t => t.Id), Does.Contain("t9"), "the other client's config");
        var console = new TestConsole();
        console.Profile.Width = 200;
        await new ShellRunner(viewer, console).ExecuteAsync("status", CancellationToken.None).WaitAsync(Wait);
        Assert.That(console.Output, Does.Contain("t9"), "the other client's status lists it");
    }

    [Test]
    public async Task ServerStopped_PromptSaysUnavailable_ThenRecovers() {
        var root = ServerFixture.NewRoot();
        try {
            var folder = ServerFixture.CopySample(root);
            var first = await ServerFixture.StartOnAsync(folder, new Uri("http://127.0.0.1:0"));
            var address = first.BaseAddress;
            await using var client = await RailwayApiClient.ConnectAsync(address, null, CancellationToken.None).WaitAsync(Wait);
            var console = new TestConsole();
            console.Profile.Width = 200;
            var runner = new ShellRunner(client, console);
            using var feedStop = new CancellationTokenSource();
            var feed = runner.RunEventFeedAsync(feedStop.Token);

            using var lostWait = new CancellationTokenSource(Wait);
            var lost = FirstAsync(client, e => e is ConnectionStateChanged { Connection: "server", State: ConnectionState.Faulted }, lostWait.Token);
            await first.DisposeAsync();
            await lost;

            Assert.That(client.Available, Is.False);
            await runner.ExecuteAsync("turnout t1 thrown", CancellationToken.None).WaitAsync(Wait);
            var status = client.Snapshot();
            Assert.Multiple(() => {
                Assert.That(console.Output, Does.Contain("connection server faulted: server unavailable"), "the prompt says so");
                Assert.That(console.Output, Does.Contain("error: server unavailable"), "a command fails clearly");
                Assert.That(status.Turnouts.All(t => t.Position == Common.Types.DCCTurnoutState.Unknown && t.Commanded is null), "old state is not shown as live");
                Assert.That(status.Blocks.All(b => b.Occupied is null));
                Assert.That(status.Connections.All(c => c.Power is null && c.Reason == "server unavailable"));
            });

            using var backWait = new CancellationTokenSource(Wait);
            var back = FirstAsync(client, e => e is ConnectionStateChanged { Connection: "server", State: ConnectionState.Connected }, backWait.Token);
            await using var second = await ServerFixture.StartOnAsync(folder, address);
            await back;

            Assert.That(client.Available, Is.True);
            Assert.That(await runner.ExecuteAsync("turnout t1 thrown", CancellationToken.None).WaitAsync(Wait), Is.True);
            Assert.That(client.Snapshot().Turnouts.Single(t => t.Id == "t1").Position, Is.EqualTo(Common.Types.DCCTurnoutState.Thrown),
                "the mirror is live again");
            await feedStop.CancelAsync();
            await feed.WaitAsync(Wait);
            Assert.That(console.Output, Does.Contain("connection server connected"));
        } finally {
            Directory.Delete(root, true);
        }
    }

    [Test]
    public async Task Mirror_EqualsServerState_AfterConcurrentEdits() {
        await using var server = await ServerFixture.StartAsync();
        await using var a = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);
        await using var b = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);

        var edits = Task.Run(async () => {
            for (var i = 0; i < 5; i++) {
                var add = await a.EditAsync([new ConfigEdit.Add(ConfigKind.Turnouts, Item($$"""{"id":"x{{i}}","connection":"sim","address":{{20 + i}}}"""))],
                    CancellationToken.None);
                Assert.That(add.Applied, Is.True, string.Join("; ", add.Errors));
            }
            var rename = await a.EditAsync([new ConfigEdit.Rename(ConfigKind.Blocks, "A", "A1")], CancellationToken.None);
            Assert.That(rename.Applied, Is.True, string.Join("; ", rename.Errors));
        });
        var commands = Task.Run(async () => {
            for (var i = 0; i < 5; i++) {
                await b.SetTurnoutAsync("t1", i % 2 == 0 ? Common.Types.DCCTurnoutState.Thrown : Common.Types.DCCTurnoutState.Closed, CancellationToken.None);
                await b.SetSimBlockAsync("C", i % 2 == 0, CancellationToken.None);
                await b.SetLocoSpeedAsync("gp9", 10 * i, Common.Types.DCCDirection.Forward, CancellationToken.None);
            }
        });
        await Task.WhenAll(edits, commands).WaitAsync(Wait);
        await server.Store.Service.WhenSignalsIdleAsync().WaitAsync(Wait);

        foreach (var client in new[] { a, b }) {
            Assert.That(await client.CatchUpAsync(CancellationToken.None).WaitAsync(Wait), Is.True, "the mirror caught up from the events alone");
            Assert.That(Json(client.Snapshot()), Is.EqualTo(Json(RailwaySnapshot.Of(server.Store))));
        }
    }

    [Test]
    public async Task Connect_RunsAScriptAgainstTheServer_WithItsToken() {
        const string token = "s3cret-token";
        await using var server = await ServerFixture.StartAsync(token);
        var script = Path.Combine(server.Folder, "..", "script.txt");
        await File.WriteAllTextAsync(script, "turnout t1 thrown\nroute A-to-C\n");

        var console = new TestConsole();
        console.Profile.Width = 200;
        var code = await Cli.CliApp.RunAsync(["connect", server.BaseAddress.ToString(), "--token", token, "--script", script], console).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(code, Is.EqualTo(0), console.Output);
            Assert.That(console.Output, Does.Contain("connected to"));
            Assert.That(console.Output, Does.Contain("t1  wants thrown  is thrown"), "the read after the command shows it");
            Assert.That(console.Output, Does.Not.Contain(token), "the token is never printed");
        });
    }

    [Test]
    public async Task Connect_WithoutTheToken_FailsClearly() {
        const string token = "s3cret-token";
        await using var server = await ServerFixture.StartAsync(token);
        var console = new TestConsole();
        console.Profile.Width = 200;

        var code = await Cli.CliApp.RunAsync(["connect", server.BaseAddress.ToString(), "--token", "wrong"], console).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(code, Is.EqualTo(1));
            Assert.That(console.Output, Does.Contain("error: cannot reach the server at").And.Contain("the server refused the token"));
            Assert.That(console.Output, Does.Not.Contain(token).And.Not.Contain("wrong"));
        });
    }

    private static string Json(RailwaySnapshot s) => JsonSerializer.Serialize(s, ApiJson.Options);

    private static JsonElement Item(string json) {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    /// <summary>Completes with the first event of <paramref name="client"/> matching <paramref name="match"/>; subscribed at the call.</summary>
    private static Task<RailwayEvent> FirstAsync(IRailwayControl client, Func<RailwayEvent, bool> match, CancellationToken ct) {
        var events = client.ReadEventsAsync(ct);
        return Task.Run(async () => {
            await foreach (var e in events.WithCancellation(ct)) {
                if (match(e)) return e;
            }
            throw new InvalidOperationException("the event stream ended");
        }, CancellationToken.None);
    }
}
