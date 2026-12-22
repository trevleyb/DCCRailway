using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Server.Endpoints;
using DCCRailway.Controller.Connections.Plugins;

namespace DCCRailway.Server.Test;

/// <summary>
/// "Test these settings" says the command station answered only when it did: a connection that can be asked something
/// (<see cref="IConnectionCheck"/>) is asked, whether the test opened it or the railway is running it. Trevor, 2026-12-22.
/// </summary>
[TestFixture]
public class ConnectionCheckTests {
    private sealed class Asked(Func<Task<string>> answer) : ConnectionBase(new ConnectionConfig { Id = "pc", Plugin = "Fake" }, Serilog.Core.Logger.None), IConnectionCheck {
        protected override Task OpenAsync(CancellationToken ct) => Task.CompletedTask;
        protected override Task CloseAsync(CancellationToken ct) => Task.CompletedTask;
        public Task<string> CheckAsync(CancellationToken ct = default) => answer();
        public Task<string> VersionAsync(CancellationToken ct = default) => answer();
    }

    private sealed class NotAsked() : ConnectionBase(new ConnectionConfig { Id = "sim", Plugin = "Fake" }, Serilog.Core.Logger.None) {
        protected override Task OpenAsync(CancellationToken ct) => Task.CompletedTask;
        protected override Task CloseAsync(CancellationToken ct) => Task.CompletedTask;
    }

    [Test]
    public async Task A_running_connection_that_answers_is_said_to_work_with_its_answer() {
        await using var conn = new Asked(() => Task.FromResult("the command station answered (USB interface 7.3.3)"));

        var reply = await SystemEndpoints.Checked(conn, "In use by connection 'pc', which is connected", null, CancellationToken.None);

        Assert.That((reply.Ok, reply.Message), Is.EqualTo((true, "In use by connection 'pc', which is connected; the command station answered (USB interface 7.3.3)")));
    }

    [Test]
    public async Task A_running_connection_that_does_not_answer_is_not_said_to_work() {
        await using var conn = new Asked(() => throw new PluginRefusedException("the command station did not answer (No reply from the command station within 2000 ms)"));

        var reply = await SystemEndpoints.Checked(conn, "In use by connection 'pc', which is connected", null, CancellationToken.None);

        Assert.That((reply.Ok, reply.Message), Is.EqualTo((false,
            "In use by connection 'pc', which is connected, but the command station did not answer (No reply from the command station within 2000 ms)")));
    }

    [Test] // final review: a drop between the state check and the question gave a server error
    public async Task A_check_that_throws_anything_says_why_and_does_not_work() {
        await using var conn = new Asked(() => throw new InvalidOperationException("Connection pc is Faulted: unplugged"));

        var reply = await SystemEndpoints.Checked(conn, "In use by connection 'pc', which is connected", null, CancellationToken.None);

        Assert.That((reply.Ok, reply.Message), Is.EqualTo((false, "In use by connection 'pc', which is connected, but Connection pc is Faulted: unplugged")));
    }

    [Test]
    public async Task A_connection_that_cannot_be_asked_keeps_its_words() {
        await using var conn = new NotAsked();

        var reply = await SystemEndpoints.Checked(conn, "Connected in 12 ms", 12, CancellationToken.None);

        Assert.That((reply.Ok, reply.Message, reply.Ms), Is.EqualTo((true, "Connected in 12 ms", (int?)12)));
    }
}
