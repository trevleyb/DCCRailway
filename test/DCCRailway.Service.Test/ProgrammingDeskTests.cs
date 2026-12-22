using System.Diagnostics;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Exceptions;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Programming;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Programming;
using DCCRailway.Service.Test.Fakes;
using Serilog.Core;

namespace DCCRailway.Service.Test;

/// <summary>The desk in front of the connections' programming: which connection, what is refused, and the progress events.</summary>
[TestFixture]
public class ProgrammingDeskTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private const string MovingText = "stop the trains on 'simA' first: programming on the programming track can cut the layout's power";
    private const string BusyText = "the programming track on 'simA' is in use: wait for it to finish";
    private const string PowerText = "turn the power on for 'simA' first: programming on the main needs it";
    private const string PowerNotKnownText =
        "the power of 'simA' is not known since the server started (the command station cannot be asked): turn it on in the app first, then program on the main";

    private static async Task WaitUntil(Func<bool> condition, string because) {
        var sw = Stopwatch.StartNew();
        while (!condition()) {
            if (sw.Elapsed > Wait) Assert.Fail($"Timed out waiting: {because}");
            await Task.Delay(5);
        }
    }

    private static ConnectionPluginRegistry Registry() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return r;
    }

    private static ConnectionConfig Sim(string name, Dictionary<string, string>? options = null) =>
        new() { Name = name, Plugin = "Simulator", Options = options ?? new Dictionary<string, string>() };

    private static RailwayConfig Layout(ConnectionConfig? simA = null, string? defaultConnection = "simA") => new() {
        Connections = [simA ?? Sim("simA"), Sim("simB")],
        DefaultThrottleConnection = defaultConnection,
        Locos = [new LocoConfig("loco-a", 3, "simA"), new LocoConfig("loco-b", 3204, "simB")]
    };

    private static async Task<RailwayService> Started(RailwayConfig? config = null) {
        var svc = new RailwayService(config ?? Layout(), Registry(), Logger.None, new CountingTimeProvider());
        await svc.StartAsync();
        return svc;
    }

    private static List<CvProgress> Progress(RailwayService svc) {
        var events = new List<CvProgress>();
        svc.EventRaised += (_, e) => {
            if (e is CvProgress p) lock (events) events.Add(p);
        };
        return events;
    }

    private static CvProgress[] Snapshot(List<CvProgress> events) {
        lock (events) return events.ToArray();
    }

    [Test]
    public async Task A_read_on_the_default_connection_answers_and_publishes_progress() {
        await using var svc = await Started();
        var progress = Progress(svc);
        var cause = new EventCause(EventCause.Client, "web app");

        var (connection, results) = await svc.Programming.ReadAsync(null, [1, 29], CancellationToken.None, cause).WaitAsync(Wait);

        Assert.That(connection, Is.EqualTo("simA"));
        Assert.That(results.Select(r => r.Value), Is.EqualTo(new byte?[] { 3, 6 }));
        var events = Snapshot(progress);
        Assert.That(events.Select(e => (e.Track, e.Write, e.Cv, e.Value, e.Done, e.Total)),
            Is.EqualTo(new[] { (CvProgress.Programming, false, 1, (byte?)3, 1, 2), (CvProgress.Programming, false, 29, (byte?)6, 2, 2) }));
        Assert.That(events.Select(e => e.Cause), Has.All.EqualTo(cause));
        Assert.That(events.Select(e => e.Connection), Has.All.EqualTo("simA"));
    }

    [Test]
    public async Task The_programming_track_is_refused_while_a_train_moves() {
        await using var svc = await Started();
        var progress = Progress(svc);
        await svc.SetLocoSpeedAsync("loco-a", 20, DCCDirection.Forward).WaitAsync(Wait);
        await WaitUntil(() => svc.State.Loco("simA", new DCCAddress(3, DCCAddressType.Short))?.Speed == 20, "loco-a moving");

        var ex = Assert.ThrowsAsync<ProgrammingRefusedException>(() => svc.Programming.ReadAsync("simA", [1], CancellationToken.None));

        Assert.That(ex!.Message, Is.EqualTo(MovingText));
        Assert.That(Snapshot(progress), Is.Empty);
    }

    /// <summary>Renames the running connection simA to simX (it keeps running, under its old name inside).</summary>
    private static async Task RenameSimA(RailwayService svc) {
        var outcome = ConfigEdits.Apply(svc.Config, [new ConfigEdit.Rename(ConfigKind.Connections, "simA", "simX")]);
        await svc.ApplyConfigAsync(outcome.Next, outcome.Renames, outcome.Identity, CancellationToken.None).WaitAsync(Wait);
    }

    [Test] // after a rename the desk looked under the running connection's old name: no train was seen moving
    public async Task After_a_rename_the_programming_track_is_still_refused_while_a_train_moves() {
        await using var svc = await Started();
        await RenameSimA(svc);
        await svc.SetLocoSpeedAsync("loco-a", 20, DCCDirection.Forward).WaitAsync(Wait);
        await WaitUntil(() => svc.State.AnyMoving("simX"), "loco-a moving");

        var ex = Assert.ThrowsAsync<ProgrammingRefusedException>(() => svc.Programming.ReadAsync("simX", [1], CancellationToken.None));

        Assert.That(ex!.Message, Is.EqualTo(MovingText.Replace("simA", "simX")));
    }

    [Test] // it said the power of 'simA' was not known since the server started
    public async Task After_a_rename_a_main_write_finds_the_power_on() {
        await using var svc = await Started();
        await RenameSimA(svc);
        var progress = Progress(svc);
        await svc.SetPowerAsync(true, "simX").WaitAsync(Wait);
        await WaitUntil(() => svc.State.Power("simX") == true, "simX power on");

        var (_, results) = await svc.Programming.WriteOnMainAsync("loco-a", [new CvValue(3, 9)], CancellationToken.None).WaitAsync(Wait);

        Assert.That(results, Is.EqualTo(new[] { new CvResult(3, 9, null) }));
        Assert.That(Snapshot(progress).Select(p => p.Connection), Is.EqualTo(new[] { "simX" }));
    }

    [Test]
    public async Task After_a_rename_a_session_is_named_by_the_new_name() {
        await using var svc = await Started();
        await RenameSimA(svc);
        var progress = Progress(svc);

        var (connection, _) = await svc.Programming.ReadAsync(null, [1], CancellationToken.None).WaitAsync(Wait);

        Assert.That(connection, Is.EqualTo("simX"));
        Assert.That(Snapshot(progress).Select(p => p.Connection), Is.EqualTo(new[] { "simX" }));
        Assert.That(svc.Programming.TrackInUse("simX"), Is.False);
    }

    [Test]
    public async Task A_train_moving_on_another_connection_does_not_stop_the_programming_track() {
        await using var svc = await Started();
        await svc.SetLocoSpeedAsync("loco-b", 20, DCCDirection.Forward).WaitAsync(Wait);
        await WaitUntil(() => svc.State.Loco("simB", new DCCAddress(3204, DCCAddressType.Long))?.Speed == 20, "loco-b moving");

        var (_, results) = await svc.Programming.ReadAsync("simA", [1], CancellationToken.None).WaitAsync(Wait);

        Assert.That(results.Single().Value, Is.EqualTo(3));
    }

    [Test]
    public async Task A_second_session_on_one_programming_track_is_refused() {
        await using var svc = await Started(Layout(Sim("simA", new() { ["programmingDelayMs"] = "200" })));
        var progress = Progress(svc);

        var first = svc.Programming.ReadAsync("simA", [1, 7, 8], CancellationToken.None);
        await WaitUntil(() => Snapshot(progress).Length >= 1, "the first session under way");
        var ex = Assert.ThrowsAsync<ProgrammingRefusedException>(() => svc.Programming.ReadAsync("simA", [1], CancellationToken.None));

        Assert.That(ex!.Message, Is.EqualTo(BusyText));
        var (_, results) = await first.WaitAsync(Wait);
        Assert.That(results, Has.Count.EqualTo(3));
        var (_, again) = await svc.Programming.ReadAsync("simA", [1], CancellationToken.None).WaitAsync(Wait);
        Assert.That(again.Single().Value, Is.EqualTo(3), "the track is free again once the first finishes");
    }

    [Test] // deferred minor of the 8A review: a client cancelling mid-session was traced as safe, with no test
    public async Task A_session_cancelled_midway_frees_the_track_and_trains_run_again() {
        await using var svc = await Started(Layout(Sim("simA", new() { ["programmingDelayMs"] = "200" })));
        var progress = Progress(svc);
        using var cancel = new CancellationTokenSource();

        var session = svc.Programming.ReadAsync("simA", [1, 7, 8, 29], cancel.Token);
        await WaitUntil(() => Snapshot(progress).Length >= 1, "the session under way");
        cancel.Cancel();

        Assert.That(async () => await session.WaitAsync(Wait), Throws.InstanceOf<OperationCanceledException>());
        var (_, again) = await svc.Programming.ReadAsync("simA", [1], CancellationToken.None).WaitAsync(Wait);
        Assert.That(again.Single().Value, Is.EqualTo(3), "the track is free again");
        await svc.SetLocoSpeedAsync("loco-a", 20, DCCDirection.Forward).WaitAsync(Wait); // and trains run
    }

    [Test]
    public async Task A_train_cannot_be_started_while_its_programming_track_is_in_use() {
        await using var svc = await Started(Layout(Sim("simA", new() { ["programmingDelayMs"] = "200" })));
        var progress = Progress(svc);

        var session = svc.Programming.ReadAsync("simA", [1, 7, 8], CancellationToken.None);
        await WaitUntil(() => Snapshot(progress).Length >= 1, "the session under way");
        var ex = Assert.ThrowsAsync<ProgrammingRefusedException>(() => svc.SetLocoSpeedAsync("loco-a", 20, DCCDirection.Forward));

        Assert.That(ex!.Message, Is.EqualTo("the programming track on 'simA' is in use: start trains when it finishes"));
        await svc.SetLocoSpeedAsync("loco-a", 0, DCCDirection.Forward).WaitAsync(Wait); // stopping is always allowed
        await svc.SetLocoSpeedAsync("loco-b", 20, DCCDirection.Forward).WaitAsync(Wait); // another connection's train runs
        await session.WaitAsync(Wait);
        await svc.SetLocoSpeedAsync("loco-a", 20, DCCDirection.Forward).WaitAsync(Wait); // and once it ends, so does this one
    }

    [Test]
    public async Task A_read_on_another_connection_runs_alongside() {
        await using var svc = await Started(Layout(Sim("simA", new() { ["programmingDelayMs"] = "200" })));

        var first = svc.Programming.ReadAsync("simA", [1, 7, 8], CancellationToken.None);
        var (connection, results) = await svc.Programming.ReadAsync("simB", [1], CancellationToken.None).WaitAsync(Wait);

        Assert.That(connection, Is.EqualTo("simB"));
        Assert.That(results.Single().Value, Is.EqualTo(3));
        Assert.That(first.IsCompleted, Is.False, "simB answered while simA was still reading");
        await first.WaitAsync(Wait);
    }

    [Test] // deferred minor of the 8A review: after a restart it said "turn the power on" though the power was on
    public async Task The_main_is_refused_while_the_power_is_not_known_and_says_why() {
        await using var svc = await Started();

        var ex = Assert.ThrowsAsync<ProgrammingRefusedException>(() =>
            svc.Programming.WriteOnMainAsync("loco-a", [new CvValue(3, 9)], CancellationToken.None));

        Assert.That(ex!.Message, Is.EqualTo(PowerNotKnownText));
    }

    [Test]
    public async Task The_main_is_refused_with_the_power_off() {
        await using var svc = await Started();
        await svc.SetPowerAsync(false, "simA").WaitAsync(Wait);
        await WaitUntil(() => svc.State.Power("simA") == false, "simA power off");
        var progress = Progress(svc);

        var ex = Assert.ThrowsAsync<ProgrammingRefusedException>(() =>
            svc.Programming.WriteOnMainAsync("loco-a", [new CvValue(3, 9)], CancellationToken.None));

        Assert.That(ex!.Message, Is.EqualTo(PowerText));
        Assert.That(Snapshot(progress), Is.Empty);
        Assert.That(svc.Connections["simA"].GetService<ISimulatorControl>().MainCvs(new DCCAddress(3, DCCAddressType.Short)), Is.Empty);
    }

    [Test]
    public async Task A_main_write_goes_to_the_locos_connection_and_address() {
        await using var svc = await Started();
        var progress = Progress(svc);
        await svc.SetPowerAsync(true, "simA").WaitAsync(Wait);
        await WaitUntil(() => svc.State.Power("simA") == true, "simA power on");

        var (loco, results) = await svc.Programming.WriteOnMainAsync("loco-a", [new CvValue(3, 9)], CancellationToken.None).WaitAsync(Wait);

        Assert.That(loco, Is.EqualTo("loco-a"));
        Assert.That(results, Is.EqualTo(new[] { new CvResult(3, 9, null) }));
        Assert.That(svc.Connections["simA"].GetService<ISimulatorControl>().MainCvs(new DCCAddress(3, DCCAddressType.Short))[3], Is.EqualTo(9));
        Assert.That(Snapshot(progress).Select(p => (p.Track, p.Write)), Is.EqualTo(new[] { (CvProgress.Main, true) }));
    }

    [Test]
    public async Task A_write_on_the_programming_track_is_read_back() {
        await using var svc = await Started();

        var (_, written) = await svc.Programming.WriteAsync("simA", [new CvValue(1, 44)], CancellationToken.None).WaitAsync(Wait);
        var (_, read) = await svc.Programming.ReadAsync("simA", [1], CancellationToken.None).WaitAsync(Wait);

        Assert.That(written.Single(), Is.EqualTo(new CvResult(1, 44, null)));
        Assert.That(read.Single().Value, Is.EqualTo(44));
    }

    [TestCase(0)]
    [TestCase(1025)]
    public async Task A_cv_out_of_range_is_refused(int cv) {
        await using var svc = await Started();

        Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => svc.Programming.ReadAsync("simA", [cv], CancellationToken.None));
        Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => svc.Programming.WriteAsync("simA", [new CvValue(cv, 1)], CancellationToken.None));
    }

    [TestCase(0)]
    [TestCase(257)]
    public async Task Too_few_or_too_many_cvs_are_refused(int count) {
        await using var svc = await Started();

        Assert.ThrowsAsync<FormatException>(() => svc.Programming.ReadAsync("simA", Enumerable.Range(1, count).ToArray(), CancellationToken.None));
    }

    [Test]
    public async Task A_write_listing_a_cv_twice_is_refused() {
        await using var svc = await Started();

        var ex = Assert.ThrowsAsync<FormatException>(() =>
            svc.Programming.WriteAsync("simA", [new CvValue(3, 1), new CvValue(3, 2)], CancellationToken.None));

        Assert.That(ex!.Message, Is.EqualTo("CV 3 is listed twice"));
    }

    [Test]
    public async Task With_several_connections_and_no_default_one_must_be_chosen() {
        await using var svc = await Started(Layout(defaultConnection: null));

        var ex = Assert.ThrowsAsync<FormatException>(() => svc.Programming.ReadAsync(null, [1], CancellationToken.None));

        Assert.That(ex!.Message, Does.StartWith("choose a connection"));
    }

    [Test]
    public async Task An_unknown_connection_is_said() {
        await using var svc = await Started();

        Assert.ThrowsAsync<UnknownEntityException>(() => svc.Programming.ReadAsync("nowhere", [1], CancellationToken.None));
    }

    [Test]
    public void CvProgress_round_trips_as_json() {
        RailwayEvent e = new CvProgress("simA", CvProgress.Programming, false, 29, 6, null, 2, 3) { Cause = new EventCause(EventCause.Client, "web app") };

        var json = ApiJson.Event(e);
        var back = ApiJson.ParseEvent(json);

        Assert.That(json, Does.StartWith("{\"type\":\"CvProgress\""));
        Assert.That(back, Is.EqualTo(e with { At = back!.At }));
    }
}
