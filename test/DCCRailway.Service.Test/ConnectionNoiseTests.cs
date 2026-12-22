using DCCRailway.Controller.Connections;
using DCCRailway.Service.Test.Fakes;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace DCCRailway.Service.Test;

/// <summary>
/// The log says a connection faulted once, when it does. A command or poll cut off by the connection's own close or
/// reconnect (Trevor's PowerCab log, 2026-12-22: an AIU read on a port the reconnect had just closed) is not a second
/// fault and not a warning with a stack trace.
/// </summary>
[TestFixture]
public class ConnectionNoiseTests {
    private sealed class Sink : ILogEventSink {
        private readonly List<LogEvent> _events = [];
        public void Emit(LogEvent e) { lock (_events) _events.Add(e); }
        public LogEvent[] At(LogEventLevel level) { lock (_events) return _events.Where(e => e.Level == level).ToArray(); }
    }

    private static (FakeConnection Conn, Sink Sink, CountingTimeProvider Time) Make() {
        var sink = new Sink();
        var logger = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(sink).CreateLogger();
        var time = new CountingTimeProvider();
        return (new FakeConnection(time, "cab", logger), sink, time);
    }

    [Test]
    public async Task A_fault_while_already_faulted_is_not_logged_as_an_error() {
        var (conn, sink, _) = Make();
        await using var _c = conn;
        await conn.ConnectAsync();

        conn.Fault(new TimeoutException("No reply from the command station within 2000 ms"));
        conn.Fault(new IOException("Could not read from the Command Station"));

        Assert.That(conn.State, Is.EqualTo(ConnectionState.Faulted));
        Assert.That(sink.At(LogEventLevel.Error).Select(e => e.RenderMessage()),
            Is.EqualTo(new[] { "Connection \"cab\" faulted: \"No reply from the command station within 2000 ms\"" }));
    }

    [Test]
    public async Task A_poll_that_fails_once_the_connection_is_lost_is_not_a_warning() {
        var (conn, sink, time) = Make();
        await using var _c = conn;
        var polling = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        conn.Poller("AIU cab 6", TimeSpan.FromMilliseconds(250), async _ => {
            polling.TrySetResult();
            await release.Task;
            throw new IOException("Could not read from the Command Station: the port was closed");
        });
        await conn.ConnectAsync();
        time.Advance(TimeSpan.FromMilliseconds(250));
        await polling.Task.WaitAsync(TimeSpan.FromSeconds(5));

        conn.Fault(new TimeoutException("No reply"));
        release.SetResult();
        await Task.Delay(100);

        Assert.That(sink.At(LogEventLevel.Warning).Where(e => e.RenderMessage().Contains("poller")), Is.Empty);
    }

    /// <summary>
    /// A port the adapter could not open (not there, in use) is said in a line, with no stack trace: it is the cable or the
    /// port, not the program (Trevor's log, 2026-12-23). Anything else that fails an open keeps its stack trace.
    /// </summary>
    [Test]
    public async Task A_port_that_cannot_be_opened_is_a_warning_without_a_stack_trace() {
        var (conn, sink, _) = Make();
        await using var _c = conn;
        conn.FailOpens = 2;
        conn.OpenError = new DCCRailway.Controller.Exceptions.AdapterException("serial", "could not open /dev/cu.X: the port is not there (is the cable plugged in?)",
            new UnauthorizedAccessException("denied"));

        await conn.ConnectAsync();
        conn.OpenError = null;
        await conn.ConnectAsync();

        var opens = sink.At(LogEventLevel.Warning).Where(e => e.RenderMessage().Contains("open failed")).ToArray();
        Assert.That(opens, Has.Length.EqualTo(2));
        Assert.Multiple(() => {
            Assert.That(opens[0].Exception, Is.Null, "the port: no stack trace");
            Assert.That(opens[0].RenderMessage(), Does.Contain("the port is not there"));
            Assert.That(opens[1].Exception, Is.Not.Null, "anything else keeps it");
        });
    }
}
