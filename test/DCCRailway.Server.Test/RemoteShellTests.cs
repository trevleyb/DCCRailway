using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using DCCRailway.Cli.Control;
using DCCRailway.Cli.Shell;
using DCCRailway.Client;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Rules;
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
    private static string[] Script => [.. BaseScript[..^7], .. EdgeScript, .. BaseScript[^7..]];

    /// <summary>
    /// The cases where the two used to differ: a rule book's warnings, a power command that fails on one connection (one
    /// that never connects), and a mast on that connection, out of step because its aspect can never be sent.
    /// </summary>
    private static string[] EdgeScript => [
        $"rules set extra {ExtraBook}",
        "rules table extra block-signal",
        """add connection {"id":"real","plugin":"NCEPowerCab","adapter":{"type":"NCEUSBSerial","port":"/dev/null"}}""",
        "power on",
        "power off real",
        """add signal {"id":"R-end","system":"demo","heads":[{"name":"top","driver":"lamp-outputs","connection":"real","lamps":{"red":1,"yellow":2,"green":3}},{"name":"bottom","driver":"lamp-outputs","connection":"real","lamps":{"red":4,"yellow":5,"green":6}}],"rules":{"pattern":"block-signal","next":"B","nextSignal":"B-end"}}""",
        "signals",
        "why R-end",
        "remove signal R-end",
        "remove connection real",
        "rules remove extra",
    ];

    /// <summary>A copy of the demo rule book under another name, for <c>rules set</c>.</summary>
    private static readonly string ExtraBook = WriteExtraBook();

    private static string WriteExtraBook() {
        var path = Path.Combine(Path.GetTempPath(), $"dcc-extra-{Guid.NewGuid():N}.rules");
        var demo = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", "layout-demo", "rules", "demo.rules"));
        File.WriteAllText(path, demo.Replace("book \"demo\"", "book \"extra\"", StringComparison.Ordinal));
        return path;
    }

    [OneTimeTearDown]
    public void DeleteExtraBook() => File.Delete(ExtraBook);

    private static readonly string[] BaseScript = [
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
            var lost = FirstAsync(client, e => e is ConnectionStateChanged { Connection: RailwayApiClient.ServerConnection, State: ConnectionState.Faulted }, lostWait.Token);
            await first.DisposeAsync();
            await lost;

            Assert.That(client.Available, Is.False);
            await runner.ExecuteAsync("turnout t1 thrown", CancellationToken.None).WaitAsync(Wait);
            var status = client.Snapshot();
            Assert.Multiple(() => {
                Assert.That(console.Output, Does.Contain("connection (server) faulted: server unavailable"), "the prompt says so");
                Assert.That(console.Output, Does.Contain("error: server unavailable"), "a command fails clearly");
                Assert.That(status.Turnouts.All(t => t.Position == Common.Types.DCCTurnoutState.Unknown && t.Commanded is null), "old state is not shown as live");
                Assert.That(status.Blocks.All(b => b.Occupied is null));
                Assert.That(status.Connections.All(c => c.Power is null && c.Reason == "server unavailable"));
            });

            using var backWait = new CancellationTokenSource(Wait);
            var back = FirstAsync(client, e => e is ConnectionStateChanged { Connection: RailwayApiClient.ServerConnection, State: ConnectionState.Connected }, backWait.Token);
            await using var second = await ServerFixture.StartOnAsync(folder, address);
            await back;

            Assert.That(client.Available, Is.True);
            Assert.That(await runner.ExecuteAsync("turnout t1 thrown", CancellationToken.None).WaitAsync(Wait), Is.True);
            Assert.That(client.Snapshot().Turnouts.Single(t => t.Id == "t1").Position, Is.EqualTo(Common.Types.DCCTurnoutState.Thrown),
                "the mirror is live again");
            await feedStop.CancelAsync();
            await feed.WaitAsync(Wait);
            Assert.That(console.Output, Does.Contain("connection (server) connected"));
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
            Assert.That(Json(client.Snapshot()), Is.EqualTo(Json(RailwaySnapshots.Of(server.Store))));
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

    [Test]
    public async Task Connect_WithAWrongToken_ThrowsUnauthorized_WithTheShellsWording() {
        await using var server = await ServerFixture.StartAsync("s3cret-token");

        var ex = Assert.ThrowsAsync<UnauthorizedException>(() =>
            RailwayApiClient.ConnectAsync(server.BaseAddress, "wrong", CancellationToken.None).WaitAsync(Wait));

        Assert.That(ex!.Message, Does.StartWith("cannot reach the server at").And.Contain("the server refused the token (give it with --token or DCC_TOKEN)"));
        Assert.That(ex, Is.InstanceOf<InvalidOperationException>(), "callers that catch InvalidOperationException still do");
    }

    [Test]
    public async Task A_command_the_server_refuses_with_401_throws_Unauthorized() {
        const string token = "s3cret-token";
        await using var server = await ServerFixture.StartAsync(token);
        using var handler = new RefusingHandler { InnerHandler = new HttpClientHandler() };
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, token, CancellationToken.None, handler: handler).WaitAsync(Wait);

        handler.Refuse = true; // as if the server's token had changed since
        var ex = Assert.ThrowsAsync<UnauthorizedException>(() => client.SetPowerAsync(true, null, CancellationToken.None).WaitAsync(Wait));

        Assert.That(ex!.Message, Is.EqualTo("the server refused the token (give it with --token or DCC_TOKEN)"));
    }

    /// <summary>Passes requests to the server until <see cref="Refuse"/>, then answers each with 401 itself.</summary>
    private sealed class RefusingHandler : DelegatingHandler {
        public volatile bool Refuse;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Refuse ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized) { RequestMessage = request }) : base.SendAsync(request, ct);
    }

    [Test]
    public async Task SettingsEdit_SameResult_InProcessAndRemote() {
        var settings = Item("""{"name":"Demo","routeStepMs":300}""");

        EditResult local;
        var root = ServerFixture.NewRoot();
        try {
            var plugins = new ConnectionPluginRegistry(Logger.None);
            plugins.ScanFolder(AppContext.BaseDirectory);
            var store = await ConfigStore.OpenAsync(ServerFixture.CopySample(root), plugins, Logger.None).WaitAsync(Wait);
            try {
                await using var control = new InProcessControl(store);
                local = await control.EditAsync([new ConfigEdit.SetSettings(settings)], CancellationToken.None).WaitAsync(Wait);
            } finally {
                await store.Service.StopAsync(CancellationToken.None);
                await store.DisposeAsync();
            }
        } finally {
            Directory.Delete(root, true);
        }
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);
        var remote = await client.EditAsync([new ConfigEdit.SetSettings(settings)], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(local.Applied && remote.Applied, Is.True);
            Assert.That(local.Warnings, Is.Not.Empty, "the checker warns about the layout on every edit");
            Assert.That(remote.Warnings, Is.EqualTo(local.Warnings));
            Assert.That(client.Config.RouteStepMs, Is.EqualTo(300), "the read after the edit shows it");
        });
    }

    [Test]
    public async Task MastGoesOutOfStep_SignalsShowsIt() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);
        Assert.That(client.Signals().Single(x => x.Mast == "before-A").InStep, Is.True);
        using var stop = new CancellationTokenSource(Wait);
        var outOfStep = FirstAsync(client, e => e is SignalStateChanged { MastId: "before-A", InStep: false }, stop.Token);

        // The masts are on sim: losing it drops what they show (it reconnects a second later).
        await client.InjectFaultAsync("sim", "cable pulled", CancellationToken.None).WaitAsync(Wait);
        await outOfStep;

        var mast = client.Signals().Single(x => x.Mast == "before-A");
        Assert.That(mast.InStep, Is.False, "the mirror applied the server's mast event");
        Assert.That(mast.Aspect, Is.Not.Null, "it still says what the rules want");
    }

    [Test]
    public async Task SignalCatalog_ReturnsTheDemosCatalog() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);

        var catalog = await client.SignalCatalogAsync(CancellationToken.None).WaitAsync(Wait);

        var demo = catalog.Systems.Single(s => s.Id == "demo");
        Assert.Multiple(() => {
            Assert.That(demo.RuleBook, Is.True);
            Assert.That(demo.Aspects, Is.EqualTo(new[] { "Clear", "Approach", "Medium to Clear", "Medium to Approach", "Stop" }));
            Assert.That(demo.Patterns.Single(p => p.Name == "turnout-signal").Slots.Select(s => s.Kind),
                Is.EqualTo(new[] { "block", "turnout", "block", "signal", "signal" }));
        });
    }

    [Test]
    public async Task RuleBookText_reads_the_text_and_null_for_none() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);

        var text = await client.RuleBookTextAsync("demo", CancellationToken.None).WaitAsync(Wait);
        var none = await client.RuleBookTextAsync("nope", CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(text, Does.Contain("book \"demo\""));
            Assert.That(none, Is.Null);
        });
    }

    [Test]
    public async Task BusyLayout_CommandsDoNotStall() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);
        using var busy = new CancellationTokenSource();
        // Trains running: a block flips as fast as the service takes it, each flip re-evaluating signals.
        var traffic = Task.Run(async () => {
            for (var i = 0; !busy.IsCancellationRequested; i++) await server.Store.Service.SetSimBlockAsync("E", i % 2 == 0);
        });
        try {
            var slowest = TimeSpan.Zero;
            for (var i = 0; i < 20; i++) {
                var state = i % 2 == 0 ? Common.Types.DCCTurnoutState.Thrown : Common.Types.DCCTurnoutState.Closed;
                var timer = System.Diagnostics.Stopwatch.StartNew();
                await client.SetTurnoutAsync("t1", state, CancellationToken.None).WaitAsync(Wait);
                if (timer.Elapsed > slowest) slowest = timer.Elapsed;
                Assert.That(client.Snapshot().Turnouts.Single(t => t.Id == "t1").Position, Is.EqualTo(state), $"command {i}: the read after it shows it");
            }
            Assert.That(slowest, Is.LessThan(RailwayApiClient.CatchUpWait / 2), "no command waited out the catch-up");
        } finally {
            await busy.CancelAsync();
            await traffic.WaitAsync(Wait);
        }
    }

    [Test]
    public async Task ServerStopsAnswering_MarkedUnavailable_ThenRecovers() {
        await using var server = await ServerFixture.StartAsync();
        await using var proxy = new FreezingProxy(server.BaseAddress);
        await using var client = await RailwayApiClient.ConnectAsync(proxy.Address, null, CancellationToken.None).WaitAsync(Wait);
        await client.SetTurnoutAsync("t1", Common.Types.DCCTurnoutState.Thrown, CancellationToken.None).WaitAsync(Wait);
        var loss = TimeSpan.FromSeconds(25); // the keep-alive (5 s + 5 s) or the request timeout (10 s), whichever first
        using var lostWait = new CancellationTokenSource(loss);
        var lost = FirstAsync(client, e => e is ConnectionStateChanged { Connection: RailwayApiClient.ServerConnection, State: ConnectionState.Faulted }, lostWait.Token);

        proxy.Freeze();
        var command = Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.SetTurnoutAsync("t1", Common.Types.DCCTurnoutState.Closed, CancellationToken.None).WaitAsync(loss));
        Assert.That(command!.Message, Is.EqualTo("server unavailable"), "a command to a silent server fails, not hangs");
        await lost;

        Assert.Multiple(() => {
            Assert.That(client.Available, Is.False);
            Assert.That(client.Snapshot().Turnouts.Single(t => t.Id == "t1").Position, Is.EqualTo(Common.Types.DCCTurnoutState.Unknown),
                "old state is not shown as live");
        });

        using var backWait = new CancellationTokenSource(loss);
        // Read the moment Connected is read: the reconnect's snapshot is already in the mirror, so whoever it wakes sees live state.
        var back = SnapshotAtAsync(client, e => e is ConnectionStateChanged { Connection: RailwayApiClient.ServerConnection, State: ConnectionState.Connected }, backWait.Token);
        proxy.Thaw();
        var atConnected = await back;
        Assert.That(atConnected.Turnouts.Single(t => t.Id == "t1").Position, Is.Not.EqualTo(Common.Types.DCCTurnoutState.Unknown));
    }

    /// <summary>
    /// An event is in the mirror before it is read: a reader woken by a turnout's position event (the web app's chip) reads the
    /// new position from <see cref="RailwayApiClient.Snapshot"/>, never the old one.
    /// </summary>
    [Test]
    public async Task A_turnout_position_event_is_in_the_mirror_when_it_is_read() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);
        Assert.That(client.Snapshot().Turnouts.Single(t => t.Id == "t1").Position, Is.EqualTo(Common.Types.DCCTurnoutState.Closed));
        using var stop = new CancellationTokenSource(Wait);
        var seen = SnapshotAtAsync(client, e => e is TurnoutPositionChanged { TurnoutId: "t1", State: Common.Types.DCCTurnoutState.Thrown }, stop.Token);

        await client.SetTurnoutAsync("t1", Common.Types.DCCTurnoutState.Thrown, CancellationToken.None).WaitAsync(Wait);

        Assert.That((await seen).Turnouts.Single(t => t.Id == "t1").Position, Is.EqualTo(Common.Types.DCCTurnoutState.Thrown));
    }

    [Test]
    public async Task A_silent_stream_is_treated_as_lost() {
        await using var server = await ServerFixture.StartAsync();
        server.EventSeams.HeartbeatInterval = TimeSpan.FromMilliseconds(100);
        await using var proxy = new FreezingProxy(server.BaseAddress);
        await using var client = await RailwayApiClient.ConnectAsync(proxy.Address, null, CancellationToken.None).WaitAsync(Wait);
        client.SilenceWait = TimeSpan.FromMilliseconds(500);
        await Task.Delay(1500); // heartbeats keep a quiet but live stream up
        Assert.That(client.Available, Is.True, "heartbeats count as frames");
        proxy.Freeze();
        Assert.That(() => client.Available, Is.False.After(3000, 50));
    }

    /// <summary>
    /// An older server sends no heartbeat: outside a browser the silence limit waits for the stream's first heartbeat, so an idle
    /// stream from such a server stays up (the keep-alive ping still notices a dead one). Once a heartbeat is seen, silence counts.
    /// </summary>
    [Test]
    public async Task Outside_a_browser_silence_counts_only_after_the_first_heartbeat() {
        await using var server = await ServerFixture.StartAsync();
        server.EventSeams.HeartbeatInterval = TimeSpan.FromHours(1); // as an older server: no heartbeat
        await using var proxy = new FreezingProxy(server.BaseAddress);
        await using var client = await RailwayApiClient.ConnectAsync(proxy.Address, null, CancellationToken.None).WaitAsync(Wait);
        client.SilenceWait = TimeSpan.FromMilliseconds(300);
        Assert.That(client.SilenceArmedAtStart, Is.False, "not a browser");
        await server.Store.Service.SetSimBlockAsync("E", true); // a frame, so the next receive reads the seam
        await Task.Delay(1500);
        Assert.That(client.Available, Is.True, "no heartbeat yet: an idle stream is not lost");

        server.EventSeams.HeartbeatInterval = TimeSpan.FromMilliseconds(100);
        await server.Store.Service.SetSimBlockAsync("E", false); // the sender's next wait reads the new interval
        await Task.Delay(500);
        Assert.That(client.Available, Is.True, "heartbeats keep it up");
        proxy.Freeze();
        Assert.That(() => client.Available, Is.False.After(3000, 50), "after a heartbeat, silence counts");
    }

    /// <summary>In a browser (it cannot ping) the silence limit counts from the start, heartbeat or none.</summary>
    [Test]
    public async Task In_a_browser_silence_counts_from_the_start() {
        await using var server = await ServerFixture.StartAsync();
        server.EventSeams.HeartbeatInterval = TimeSpan.FromHours(1);
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);
        client.SilenceWait = TimeSpan.FromMilliseconds(300);
        client.SilenceArmedAtStart = true; // as in a browser
        await server.Store.Service.SetSimBlockAsync("E", true);
        Assert.That(() => client.Available, Is.False.After(3000, 50));
    }

    [Test]
    public async Task A_given_handler_carries_the_rest_calls_and_is_left_undisposed() {
        await using var server = await ServerFixture.StartAsync();
        using var handler = new CountingHandler();
        var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None, handler: handler).WaitAsync(Wait);
        await client.SetTurnoutAsync("t1", Common.Types.DCCTurnoutState.Thrown, CancellationToken.None).WaitAsync(Wait);
        await client.DisposeAsync();
        Assert.Multiple(() => {
            Assert.That(handler.Requests, Is.GreaterThan(0), "the REST call went through the handler");
            Assert.That(handler.Disposed, Is.False, "the caller's handler is not disposed with the client");
        });
        using var again = new HttpClient(handler, disposeHandler: false) { BaseAddress = server.BaseAddress };
        Assert.That((await again.GetAsync("api/state")).IsSuccessStatusCode, Is.True, "and still works");
    }

    private sealed class CountingHandler : DelegatingHandler {
        private int _requests;
        public CountingHandler() : base(new HttpClientHandler()) { }
        public int Requests => Volatile.Read(ref _requests);
        public bool Disposed { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) {
            Interlocked.Increment(ref _requests);
            return base.SendAsync(request, ct);
        }

        protected override void Dispose(bool disposing) {
            Disposed = true;
            base.Dispose(disposing);
        }
    }

    [Test]
    public async Task ClientFallsBehind_1013_ReconnectsAtOnceWithAFreshSnapshot() {
        var dropped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var logger = new Serilog.LoggerConfiguration().WriteTo.Sink(new CallbackSink(e => {
            if (e.MessageTemplate.Text.StartsWith("Event client dropped", StringComparison.Ordinal)) dropped.TrySetResult();
        })).CreateLogger();
        await using var server = await ServerFixture.StartAsync(logger: logger);
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);
        var seen = new List<RailwayEvent>();
        using var watching = new CancellationTokenSource();
        var events = client.ReadEventsAsync(watching.Token);
        var watch = Task.Run(async () => {
            try {
                await foreach (var e in events) lock (seen) seen.Add(e);
            } catch (OperationCanceledException) {
                // done
            }
        });

        // Hold the server's sends to this client while more than its queue's worth of events happen.
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.EventSeams.BeforeSend = () => release.Task;
        for (var i = 0; i < 1200 && !dropped.Task.IsCompleted; i++) await server.Store.Service.SetSimBlockAsync("E", i % 2 == 0);
        await dropped.Task.WaitAsync(Wait);
        server.EventSeams.BeforeSend = null;
        release.TrySetResult();

        await server.Store.Service.SetSimBlockAsync("E", true);
        Assert.That(await client.CatchUpAsync(CancellationToken.None).WaitAsync(Wait), Is.True, "the mirror caught up on the new stream");
        await watching.CancelAsync();
        await watch.WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(client.Snapshots, Is.EqualTo(2), "one reconnect, with a fresh snapshot");
            Assert.That(client.Available, Is.True);
            Assert.That(client.Snapshot().Blocks.Single(b => b.Id == "E").Occupied, Is.True);
            lock (seen) Assert.That(seen.OfType<ConnectionStateChanged>().Where(c => c.Connection == RailwayApiClient.ServerConnection), Is.Empty, "falling behind is not losing the server");
        });
    }

    [Test]
    public async Task Rehearse_through_the_client() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);

        var r = await client.RehearseRouteAsync("A-to-B", CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(r.Route, Is.EqualTo("A-to-B"));
            Assert.That(r.Moves.Concat(r.Stays).Select(m => m.Turnout), Is.EquivalentTo(new[] { "t1", "t2" }));
            Assert.That(server.Store.Service.RouteStateOf("A-to-B"), Is.EqualTo(DCCRailway.Service.Routes.RouteState.Inactive));
        });
    }

    [Test]
    public async Task SetDisplay_GoesThroughTheClient() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);

        var result = await client.EditAsync([new ConfigEdit.SetDisplay(Item("""{"showLabels":false}"""))], CancellationToken.None).WaitAsync(Wait);

        Assert.That(result.Applied, Is.True, string.Join("; ", result.Errors));
        Assert.That(() => client.Snapshot().Config.Display?.ShowLabels, Is.False.After(5000, 50), "the snapshot the web app reads");
    }

    [Test]
    public async Task SlowEdit_LongerThanACommandsBound_SucceedsAndTheStreamStaysUp() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);
        var slow = RailwayApiClient.RequestTimeout + TimeSpan.FromSeconds(1); // past a command's bound, within an edit's
        server.RequestSeams.BeforeRequest = ctx => ctx.Request.Path == "/api/config/edits" ? Task.Delay(slow) : Task.CompletedTask;
        var lost = WatchForLoss(client, out var watching);

        var timer = System.Diagnostics.Stopwatch.StartNew();
        var result = await client.EditAsync([new ConfigEdit.SetSettings(Item("""{"routeStepMs":300}"""))], CancellationToken.None)
            .WaitAsync(RailwayApiClient.EditTimeout);
        timer.Stop();
        await watching.CancelAsync();
        var wasLost = await lost.WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(timer.Elapsed, Is.GreaterThanOrEqualTo(RailwayApiClient.RequestTimeout), "the edit was slower than a command may be");
            Assert.That(result.Applied, Is.True);
            Assert.That(client.Config.RouteStepMs, Is.EqualTo(300));
            Assert.That(client.Available, Is.True);
            Assert.That(wasLost, Is.False, "the server was never counted as lost");
        });
    }

    [Test]
    public async Task SlowEdit_PastItsBound_SaysItMayHaveApplied_ServerNotLost() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);
        client.EditWait = TimeSpan.FromSeconds(1); // a short bound, so the test need not wait 2 min
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.RequestSeams.BeforeRequest = async ctx => {
            if (ctx.Request.Path != "/api/config/edits") return;
            await Task.Delay(TimeSpan.FromSeconds(2), CancellationToken.None);
            held.TrySetResult();
        };
        var console = new TestConsole();
        console.Profile.Width = 200;
        var runner = new ShellRunner(client, console);
        var lost = WatchForLoss(client, out var watching);

        await runner.ExecuteAsync("""add turnout {"id":"t9","connection":"sim","address":9}""", CancellationToken.None).WaitAsync(Wait);
        server.RequestSeams.BeforeRequest = null;
        await held.Task.WaitAsync(Wait); // the slow request is over (whether the server then applied it is its own affair)
        await watching.CancelAsync();
        var wasLost = await lost.WaitAsync(Wait);
        var commandWent = await runner.ExecuteAsync("turnout t1 thrown", CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(console.Output, Does.Contain("the server did not answer within 1 s; the change may have been applied — run status"));
            Assert.That(console.Output, Does.Not.Contain("server unavailable"));
            Assert.That(client.Available, Is.True);
            Assert.That(wasLost, Is.False, "an edit's timeout is not a lost server");
            Assert.That(commandWent, Is.True, "commands still go");
        });
    }

    /// <summary>
    /// Route set and reset are sequences of sends, which can take longer than a single command's bound: they get an edit's long
    /// bound, and running out of it says the command may have been applied, without counting the server as lost.
    /// </summary>
    [TestCase("route A-to-B set", "/api/routes/A-to-B/set")]
    [TestCase("reset turnouts", "/api/turnouts/reset")]
    public async Task SlowSequence_PastItsBound_SaysItMayHaveApplied_ServerNotLost(string line, string path) {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);
        client.EditWait = TimeSpan.FromSeconds(1); // a short long-bound, so the test need not wait 2 min
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.RequestSeams.BeforeRequest = async ctx => {
            if (ctx.Request.Path != path) return;
            await Task.Delay(TimeSpan.FromSeconds(2), CancellationToken.None); // within a command's 10 s, past the 1 s bound
            held.TrySetResult();
        };
        var console = new TestConsole();
        console.Profile.Width = 200;
        var runner = new ShellRunner(client, console);
        var lost = WatchForLoss(client, out var watching);

        await runner.ExecuteAsync(line, CancellationToken.None).WaitAsync(Wait);
        server.RequestSeams.BeforeRequest = null;
        await held.Task.WaitAsync(Wait);
        await watching.CancelAsync();
        var wasLost = await lost.WaitAsync(Wait);
        var commandWent = await runner.ExecuteAsync("turnout t1 thrown", CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(console.Output, Does.Contain("the server did not answer within 1 s; the change may have been applied — run status"));
            Assert.That(console.Output, Does.Not.Contain("server unavailable"));
            Assert.That(client.Available, Is.True);
            Assert.That(wasLost, Is.False, "a sequence's timeout is not a lost server");
            Assert.That(commandWent, Is.True, "commands still go");
        });
    }

    /// <summary>
    /// An edit's own wait ends only once the config it made is in the mirror: a read straight after it (no catch-up of the
    /// test's own) shows the change, even when fetching the server's state after the edit's <c>ConfigChanged</c> is slow.
    /// </summary>
    [Test]
    public async Task Edit_ReadStraightAfter_ShowsTheChange_WhenTheStateFetchIsSlow() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);
        // Within the client's 2 s catch-up bound: the state the client fetches on ConfigChanged comes late.
        server.RequestSeams.BeforeRequest = ctx => ctx.Request.Path == "/api/state" ? Task.Delay(TimeSpan.FromSeconds(1)) : Task.CompletedTask;

        var result = await client.EditAsync([new ConfigEdit.Add(ConfigKind.Turnouts, Item("""{"id":"t9","connection":"sim","address":9}"""))],
            CancellationToken.None).WaitAsync(Wait);
        var turnouts = client.Config.Turnouts.Select(t => t.Id).ToList(); // read at once
        server.RequestSeams.BeforeRequest = null;

        Assert.That(result.Applied, Is.True, string.Join("; ", result.Errors));
        Assert.That(turnouts, Does.Contain("t9"), "the edit's wait ended before the new config was in the mirror");
    }

    /// <summary>A restart that fails once the old service is stopped reaches a <c>dcc connect</c> client, which says to restart.</summary>
    [Test]
    public async Task FailedRestart_ReachesTheClient_AsRestartRequired() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);
        using var stop = new CancellationTokenSource(Wait);
        var required = FirstAsync(client, e => e is RestartRequired, stop.Token);
        server.Store.StartService = _ => throw new IOException("port busy");

        var result = await client.RestartAsync(CancellationToken.None).WaitAsync(Wait);
        var e = (RestartRequired)await required;

        Assert.Multiple(() => {
            Assert.That(result.Applied, Is.False);
            Assert.That(e.Reason, Is.EqualTo("restart failed: port busy"));
            Assert.That(EventFormatter.Describe(e), Is.EqualTo("restart required: restart failed: port busy; run restart"));
        });
    }

    /// <summary>
    /// A restart is announced only once the new service's snapshot is in the mirror: a reader woken by
    /// <see cref="ServiceRestarted"/> sees the new config at once, never the old one.
    /// </summary>
    [Test]
    public async Task Restart_IsAnnounced_OnceItsSnapshotIsInTheMirror() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);
        var file = Path.Combine(server.Folder, "turnouts.json");
        var turnouts = JsonNode.Parse(await File.ReadAllTextAsync(file))!;
        turnouts["items"]!.AsArray().Add(JsonNode.Parse("""{"id":"t9","connection":"sim","address":9}"""));
        await File.WriteAllTextAsync(file, turnouts.ToJsonString());
        using var stop = new CancellationTokenSource(Wait);
        var seen = SnapshotAtAsync(client, e => e is ServiceRestarted, stop.Token);

        var result = await client.RestartAsync(CancellationToken.None).WaitAsync(Wait);
        var snapshot = await seen.WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(result.Applied, Is.True, string.Join("; ", result.Errors));
            Assert.That(snapshot.Config.Turnouts.Select(t => t.Id), Does.Contain("t9"), "announced before the new config was in the mirror");
            Assert.That(snapshot.Turnouts.Select(t => t.Id), Does.Contain("t9"));
        });
    }

    /// <summary>
    /// A client that connects while the server waits for a restart knows it at once, though the <see cref="RestartRequired"/>
    /// event came before anyone could read it.
    /// </summary>
    [Test]
    public async Task Connecting_WhileARestartIsRequired_KnowsWhy() {
        await using var server = await ServerFixture.StartAsync();
        server.Store.StartService = _ => throw new IOException("port busy");
        var failed = await server.Http.PostAsync("/api/config/restart", null);
        Assert.That(failed.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));

        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);

        Assert.That(() => client.RestartReason, Is.EqualTo("restart failed: port busy").After(5000, 20));
    }

    /// <summary>While stale, every read gets the same all-unknown copy, built once; fresh state ends it, and the next stale spell builds a new one.</summary>
    [Test]
    public async Task Mirror_Stale_BuildsTheUnknownCopyOnce() {
        RailwaySnapshot snapshot;
        await using (var server = await ServerFixture.StartAsync()) snapshot = RailwaySnapshots.Of(server.Store);
        var mirror = new StateMirror();
        mirror.Replace(snapshot);
        Assert.That(mirror.Snapshot(), Is.SameAs(snapshot));

        mirror.MarkStale();
        var unknown = mirror.Snapshot();
        Assert.Multiple(() => {
            Assert.That(unknown, Is.Not.SameAs(snapshot));
            Assert.That(unknown.Turnouts.Select(t => t.Position), Has.All.EqualTo(Common.Types.DCCTurnoutState.Unknown));
            Assert.That(mirror.Snapshot(), Is.SameAs(unknown), "reused, not rebuilt on every read");
        });

        mirror.Replace(snapshot with { Seq = 1 });
        Assert.That(mirror.Snapshot().Seq, Is.EqualTo(1));
        mirror.MarkStale();
        var again = mirror.Snapshot();
        Assert.Multiple(() => {
            Assert.That(again, Is.Not.SameAs(unknown), "built afresh from the new state");
            Assert.That(again.Seq, Is.EqualTo(1));
        });
        mirror.Apply(new SignalStateChanged("before-A", "Clear", false, true));
        Assert.That(mirror.Snapshot(), Is.Not.SameAs(again), "an event applied while stale is in the next copy");
    }

    /// <summary>The mirror keeps a command station's version as read, and forgets it as the server does when the connection is lost.</summary>
    [Test]
    public async Task Mirror_KeepsAConnectionsVersion_UntilItIsLost() {
        RailwaySnapshot snapshot;
        await using (var server = await ServerFixture.StartAsync()) snapshot = RailwaySnapshots.Of(server.Store);
        var id = snapshot.Connections[0].Id;
        var mirror = new StateMirror();
        mirror.Replace(snapshot);

        mirror.Apply(new ConnectionVersionRead(id.ToUpperInvariant(), "USB interface 7.3.4: a Power Cab 1.65 or later"));
        Assert.That(mirror.Snapshot().Connections[0].Version, Is.EqualTo("USB interface 7.3.4: a Power Cab 1.65 or later"));

        mirror.Apply(new ConnectionStateChanged(id, Controller.Connections.ConnectionState.Faulted, "unplugged"));
        Assert.That(mirror.Snapshot().Connections[0].Version, Is.Null);
    }

    /// <summary>The mirror keeps every sensor number's reading (set up as a sensor or not), as the AIU view shows them.</summary>
    [Test]
    public async Task Mirror_KeepsASensorNumbersReading_AsItChanges() {
        RailwaySnapshot snapshot;
        await using (var server = await ServerFixture.StartAsync()) snapshot = RailwaySnapshots.Of(server.Store);
        var mirror = new StateMirror();
        mirror.Replace(snapshot with { Readings = null });

        mirror.Apply(new SensorChanged("NCE", 81, true));
        mirror.Apply(new SensorChanged("nce", 81, false));

        Assert.That(mirror.Snapshot().Readings, Is.EqualTo(new[] { new SensorReading("NCE", 81, false) }));
    }

    /// <summary>A lost connection's readings become not known, as the server forgets them; another connection's stay.</summary>
    [Test]
    public async Task Mirror_ALostConnectionsReadings_BecomeNotKnown() {
        RailwaySnapshot snapshot;
        await using (var server = await ServerFixture.StartAsync()) snapshot = RailwaySnapshots.Of(server.Store);
        var mirror = new StateMirror();
        mirror.Replace(snapshot with { Readings = [new SensorReading("A", 80, true), new SensorReading("B", 80, true)] });

        mirror.Apply(new ConnectionStateChanged("a", Controller.Connections.ConnectionState.Faulted, "unplugged"));

        Assert.That(mirror.Snapshot().Readings, Is.EqualTo(new[] { new SensorReading("A", 80, null), new SensorReading("B", 80, true) }));
    }

    [Test]
    public async Task Mirror_OutOfOrderEvents_WaitsForTheGap_WithinItsBound() {
        RailwaySnapshot snapshot;
        await using (var server = await ServerFixture.StartAsync()) snapshot = RailwaySnapshots.Of(server.Store) with { Seq = 10 };
        var mirror = new StateMirror();
        mirror.Replace(snapshot);
        RailwayEvent Mast(string aspect) => new SignalStateChanged("before-A", aspect, false, true);

        mirror.Apply(Mast("Clear"), 12); // 12 overtook 11
        var waiting = mirror.WaitForAsync(12, Wait, CancellationToken.None);
        Assert.Multiple(() => {
            Assert.That(mirror.Seq, Is.EqualTo(10), "12 is not counted past the gap");
            Assert.That(waiting.IsCompleted, Is.False, "a reply numbered 12 waits for 11 too");
        });
        mirror.Apply(Mast("Stop"), 11);
        Assert.That(await waiting.WaitAsync(Wait), Is.True);
        Assert.That(mirror.Seq, Is.EqualTo(12));

        // A gap that never fills: the wait gives up at its bound and the count moves past it, so later waits do not stall.
        mirror.Apply(Mast("Clear"), 14);
        var timer = System.Diagnostics.Stopwatch.StartNew();
        Assert.That(await mirror.WaitForAsync(14, TimeSpan.FromMilliseconds(200), CancellationToken.None).WaitAsync(Wait), Is.False, "gave up at its bound");
        Assert.That(timer.Elapsed, Is.LessThan(Wait));
        Assert.That(mirror.Seq, Is.EqualTo(14));
        Assert.That(await mirror.WaitForAsync(14, TimeSpan.FromMilliseconds(1), CancellationToken.None), Is.True, "the next wait is immediate");
    }

    [Test]
    public void FirstConnect_ToAServerThatNeverAnswers_SaysSo() {
        var silent = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        silent.Start(); // accepts (the OS does) but never answers
        try {
            var address = new Uri($"http://127.0.0.1:{((System.Net.IPEndPoint)silent.LocalEndpoint).Port}/");
            var ex = Assert.ThrowsAsync<InvalidOperationException>(() =>
                RailwayApiClient.ConnectAsync(address, null, CancellationToken.None).WaitAsync(RailwayApiClient.RequestTimeout + Wait));
            Assert.That(ex!.Message, Is.EqualTo($"cannot reach the server at {address}: the server did not answer within 10 s"));
        } finally {
            silent.Stop();
        }
    }

    /// <summary>Completes true if the client counts the server as lost before <paramref name="watching"/> is cancelled.</summary>
    private static Task<bool> WatchForLoss(RailwayApiClient client, out CancellationTokenSource watching) {
        var stop = new CancellationTokenSource();
        watching = stop;
        var events = client.ReadEventsAsync(stop.Token);
        return Task.Run(async () => {
            try {
                await foreach (var e in events) {
                    if (e is ConnectionStateChanged { Connection: RailwayApiClient.ServerConnection, State: not ConnectionState.Connected }) return true;
                }
            } catch (OperationCanceledException) {
                // done watching
            }
            return false;
        });
    }

    private sealed class CallbackSink(Action<Serilog.Events.LogEvent> write) : Serilog.Core.ILogEventSink {
        public void Emit(Serilog.Events.LogEvent logEvent) => write(logEvent);
    }

    /// <summary>The snapshot's JSON without its sequence number (the mirror's is where its last snapshot left it).</summary>
    private static string Json(RailwaySnapshot s) => JsonSerializer.Serialize(s with { Seq = 0 }, ApiJson.Options);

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

    /// <summary>The client's snapshot, read the moment the first event matching <paramref name="match"/> is read; subscribed at the call.</summary>
    private static Task<RailwaySnapshot> SnapshotAtAsync(IRailwayControl client, Func<RailwayEvent, bool> match, CancellationToken ct) {
        var events = client.ReadEventsAsync(ct);
        return Task.Run(async () => {
            await foreach (var e in events.WithCancellation(ct)) {
                if (match(e)) return client.Snapshot();
            }
            throw new InvalidOperationException("the event stream ended");
        }, CancellationToken.None);
    }
}
