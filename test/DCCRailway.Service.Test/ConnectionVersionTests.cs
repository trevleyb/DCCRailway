using System.Collections.Concurrent;
using System.Diagnostics;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Test.Fakes;
using Serilog.Core;

namespace DCCRailway.Service.Test;

/// <summary>A connection that can be asked its command station's version; the answer a test sets.</summary>
public sealed class VersionedConnection(string name, Func<Task<string>> version)
    : ConnectionBase(new ConnectionConfig { Name = name, Plugin = "VersionFake" }, Serilog.Core.Logger.None), IConnectionCheck {
    public int Asked;
    protected override Task OpenAsync(CancellationToken ct) => Task.CompletedTask;
    protected override Task CloseAsync(CancellationToken ct) => Task.CompletedTask;
    public Task<string> CheckAsync(CancellationToken ct = default) => throw new NotSupportedException();
    public Task<string> VersionAsync(CancellationToken ct = default) {
        Interlocked.Increment(ref Asked);
        return version();
    }
    public void Fault(Exception ex) => ReportFault(ex);
}

[ConnectionPlugin("VersionFake")]
public sealed class VersionFakeFactory : IConnectionFactory {
    internal static readonly ConcurrentDictionary<string, Func<Task<string>>> Answers = new();
    internal static readonly ConcurrentDictionary<string, VersionedConnection> Made = new();

    public IConnection Create(ConnectionConfig config, Serilog.ILogger logger) =>
        Made[config.Name] = new VersionedConnection(config.Name, Answers[config.Name]);
}

/// <summary>
/// The command station's version is read when its connection comes up, and shown on the connection's card without pressing
/// Test (Trevor, 2026-12-23). It is forgotten when the connection is lost; a station that does not answer shows none.
/// </summary>
[TestFixture]
public class ConnectionVersionTests {
    private static RailwayService NewService(string conn, Func<Task<string>> answer) {
        VersionFakeFactory.Answers[conn] = answer;
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(VersionFakeFactory));
        return new RailwayService(new RailwayConfig { Connections = [new ConnectionConfig { Name = conn, Plugin = "VersionFake" }] }, r, Logger.None,
            new CountingTimeProvider());
    }

    private static async Task WaitUntil(Func<bool> condition, string because) {
        var sw = Stopwatch.StartNew();
        while (!condition()) {
            if (sw.Elapsed > TimeSpan.FromSeconds(2)) Assert.Fail($"Timed out waiting: {because}");
            await Task.Delay(5);
        }
    }

    [Test]
    public async Task A_connection_that_comes_up_has_its_version_read_and_published() {
        var conn = $"pc{Guid.NewGuid():N}";
        await using var svc = NewService(conn, () => Task.FromResult("USB interface 7.3.4: a Power Cab 1.65 or later"));
        var events = new List<RailwayEvent>();
        svc.EventRaised += (_, e) => { lock (events) events.Add(e); };

        await svc.StartAsync();
        await WaitUntil(() => svc.State.ConnectionVersion(conn) is not null, "the version read");

        Assert.That(svc.State.ConnectionVersion(conn), Is.EqualTo("USB interface 7.3.4: a Power Cab 1.65 or later"));
        Assert.That(RailwaySnapshots.Of(svc, 1).Connections.Single().Version, Is.EqualTo("USB interface 7.3.4: a Power Cab 1.65 or later"));
        lock (events) Assert.That(events.OfType<ConnectionVersionRead>().Select(v => (v.Connection, v.Version)),
            Is.EqualTo(new[] { (conn, "USB interface 7.3.4: a Power Cab 1.65 or later") }));
    }

    [Test]
    public async Task A_lost_connection_forgets_its_version() {
        var conn = $"pc{Guid.NewGuid():N}";
        await using var svc = NewService(conn, () => Task.FromResult("serial, version 6.2.1"));
        await svc.StartAsync();
        await WaitUntil(() => svc.State.ConnectionVersion(conn) is not null, "the version read");

        VersionFakeFactory.Made[conn].Fault(new IOException("unplugged"));
        await WaitUntil(() => svc.State.Connection(conn) == ConnectionState.Faulted, "faulted");

        Assert.That(svc.State.ConnectionVersion(conn), Is.Null);
        Assert.That(RailwaySnapshots.Of(svc, 1).Connections.Single().Version, Is.Null);
    }

    [Test] // the finishing pass's review: a read that finished while its connection was being renamed was dropped
    public async Task A_version_read_that_answers_after_a_rename_is_shown_under_the_new_name() {
        var conn = $"pc{Guid.NewGuid():N}";
        var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var svc = NewService(conn, () => answer.Task);
        await svc.StartAsync();
        await WaitUntil(() => VersionFakeFactory.Made[conn].Asked > 0, "asked");

        var outcome = ConfigEdits.Apply(svc.Config, [new ConfigEdit.Rename(ConfigKind.Connections, conn, conn + "-renamed")]);
        await svc.ApplyConfigAsync(outcome.Next, outcome.Renames, outcome.Identity, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.That(VersionFakeFactory.Made[conn].Asked, Is.EqualTo(1), "renamed, not reopened");
        answer.SetResult("USB interface 7.3.4: a Power Cab 1.65 or later");
        await WaitUntil(() => svc.State.ConnectionVersion(conn + "-renamed") is not null, "the version under the new name");

        Assert.That(svc.State.ConnectionVersion(conn + "-renamed"), Is.EqualTo("USB interface 7.3.4: a Power Cab 1.65 or later"));
        Assert.That(svc.State.ConnectionVersion(conn), Is.Null);
    }

    [Test]
    public async Task A_command_station_that_does_not_answer_shows_no_version_and_stays_connected() {
        var conn = $"pc{Guid.NewGuid():N}";
        await using var svc = NewService(conn, () => throw new PluginRefusedException("the command station did not answer"));
        await svc.StartAsync();
        await WaitUntil(() => VersionFakeFactory.Made[conn].Asked > 0, "asked");
        await Task.Delay(50);

        Assert.That(svc.State.ConnectionVersion(conn), Is.Null);
        Assert.That(svc.State.Connection(conn), Is.EqualTo(ConnectionState.Connected));
    }
}
