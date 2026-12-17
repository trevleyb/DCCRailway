using System.Collections.Concurrent;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using Serilog.Core;

namespace DCCRailway.Service.Test;

/// <summary><see cref="ConfigStore.SwitchAsync"/>: from layout A to layout B under one root (see <see cref="LayoutTestFolders"/>).</summary>
[TestFixture]
public class LayoutSwitchTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private LayoutTestFolders _f = null!;
    private ConfigStore _store = null!;

    [SetUp]
    public async Task SetUp() {
        _f = LayoutTestFolders.WithAandB();
        _store = await ConfigStore.OpenAsync(_f.PathOf("A"), Plugins(), Logger.None).WaitAsync(Wait);
    }

    [TearDown]
    public async Task TearDown() {
        await _store.DisposeAsync();
        _f.Dispose();
    }

    private static ConnectionPluginRegistry Plugins() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return r;
    }

    /// <summary>Every event the current service's simulator raises from now on, in order, with "stop" where the service is stopped.</summary>
    private ConcurrentQueue<object> Watch() {
        var seen = new ConcurrentQueue<object>();
        _store.Service.Connections["sim"].EventRaised += (_, e) => seen.Enqueue(e);
        var stop = _store.StopService;
        _store.StopService = async s => {
            seen.Enqueue("stop");
            await stop(s);
        };
        return seen;
    }

    [Test]
    public async Task A_switch_loads_the_other_folder_and_replaces_the_service() {
        var replaced = 0;
        _store.ServiceReplaced += (_, _) => replaced++;
        var before = _store.Version;

        var r = await _store.SwitchAsync(_f.PathOf("B"), default);

        Assert.That(r.Applied, Is.True, string.Join("; ", r.Errors));
        Assert.That((_store.Folder, replaced, _store.Config.Turnouts.Single().Address), Is.EqualTo((_f.PathOf("B"), 1, 22)));
        Assert.That(_store.Version, Is.GreaterThan(before));
        Assert.That(_store.Config.Name, Is.EqualTo("Layout B"));
    }

    [Test]
    public async Task A_target_that_fails_its_check_changes_nothing() {
        _f.Write("B", "turnouts.json", LayoutTestFolders.Items("""{ "id": "t1", "connection": "nowhere", "address": 22 }"""));
        var service = _store.Service;
        var version = _store.Version;

        var r = await _store.SwitchAsync(_f.PathOf("B"), default);

        Assert.That(r.Applied, Is.False);
        Assert.That(r.Errors, Has.Some.Contains("nowhere"));
        Assert.That((_store.Folder, _store.Version, _store.Service, _store.DiskDiverged), Is.EqualTo((_f.PathOf("A"), version, service, false)));
    }

    [Test]
    public async Task Every_loco_is_stopped_before_the_switch() {
        await _store.Service.SetLocoSpeedAsync("gp9", 40, DCCDirection.Forward);
        var seen = Watch();

        Assert.That((await _store.SwitchAsync(_f.PathOf("B"), default)).Applied, Is.True);

        var events = seen.ToList();
        var stopped = events.FindIndex(e => e is LocoStateChanged { Address.Address: 3204, Speed: 0 });
        Assert.That(stopped, Is.GreaterThanOrEqualTo(0), "the loco was stopped");
        Assert.That(stopped, Is.LessThan(events.IndexOf("stop")), "before the service was stopped");
    }

    [Test]
    public async Task A_route_part_way_through_sends_nothing_more_after_the_switch() {
        var seen = Watch();
        var firstSent = new TaskCompletionSource();
        _store.Service.Connections["sim"].EventRaised += (_, e) => {
            if (e is TurnoutChanged { Address: 11 }) firstSent.TrySetResult();
        };
        var route = _store.Service.SetRouteAsync("r1", CancellationToken.None);
        await firstSent.Task.WaitAsync(Wait);
        var newSeen = new ConcurrentQueue<RailwayEvent>();
        _store.ServiceReplaced += (_, s) => s.Connections["sim"].EventRaised += (_, e) => newSeen.Enqueue(e);

        Assert.That((await _store.SwitchAsync(_f.PathOf("B"), default)).Applied, Is.True);
        try {
            await route.WaitAsync(Wait);
        } catch (Exception) {
            // the old service was disposed under it
        }
        await Task.Delay(900); // three steps' worth

        Assert.That(seen.OfType<TurnoutChanged>().Select(t => t.Address), Has.None.EqualTo(12).And.None.EqualTo(13));
        Assert.That(newSeen.OfType<TurnoutChanged>().Select(t => t.Address), Has.None.EqualTo(12).And.None.EqualTo(13));
    }

    [Test]
    public async Task Switching_to_the_loaded_folder_is_refused() {
        var r = await _store.SwitchAsync(_f.PathOf("A") + Path.DirectorySeparatorChar, default);

        Assert.That(r.Applied, Is.False);
        Assert.That(r.Errors, Is.EqualTo(new[] { "'A' is already loaded; use restart to load it again" }));
    }

    [Test]
    public async Task A_failed_start_of_the_new_layout_needs_a_restart_that_brings_the_old_one_back() {
        var start = _store.StartService;
        var once = 0;
        _store.StartService = s => Interlocked.Increment(ref once) == 1 ? throw new IOException("port busy") : start(s);

        var r = await _store.SwitchAsync(_f.PathOf("B"), default);

        Assert.That((r.Applied, _store.RestartRequired, _store.Folder), Is.EqualTo((false, true, _f.PathOf("A"))));
        Assert.That((await _store.RestartAsync(default)).Applied, Is.True);
        Assert.That((_store.RestartRequired, _store.Config.Name), Is.EqualTo((false, "Layout A")));
    }

    [Test]
    public async Task Track_power_and_turnouts_are_not_touched_by_the_switch() {
        await _store.Service.SetPowerAsync(true, null);
        var seen = Watch();

        Assert.That((await _store.SwitchAsync(_f.PathOf("B"), default)).Applied, Is.True);

        Assert.That(seen.OfType<PowerChanged>(), Is.Empty);
        Assert.That(seen.OfType<TurnoutChanged>(), Is.Empty);
    }

    [Test]
    public async Task A_single_file_config_cannot_switch() {
        await using var single = await ConfigStore.OpenAsync(
            Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "abcd-layout.json"), Plugins(), Logger.None).WaitAsync(Wait);

        var r = await single.SwitchAsync(_f.PathOf("B"), default);

        Assert.That(r.Errors, Is.EqualTo(new[] { ConfigStore.SingleFileRefusal }));
    }

    [Test]
    public async Task Check_folder_gives_the_errors_a_load_would_refuse_with() {
        _f.Write("B", "turnouts.json", LayoutTestFolders.Items("""{ "id": "t1", "connection": "nowhere", "address": 22 }"""));

        Assert.That(ConfigStore.CheckFolder(_f.PathOf("A"), Plugins()), Is.Empty);
        Assert.That(ConfigStore.CheckFolder(_f.PathOf("B"), Plugins()).Select(m => m.Text), Has.Some.Contains("nowhere"));
        await Task.CompletedTask;
    }
}
