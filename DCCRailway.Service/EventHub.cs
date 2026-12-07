using System.Runtime.CompilerServices;
using System.Threading.Channels;
using DCCRailway.Controller.Connections.Events;
using Serilog;

namespace DCCRailway.Service;

/// <summary>
/// Fans events out to <see cref="EventRaised"/> subscribers and to readers, each with its own unbounded channel.
/// <see cref="Publish"/> never blocks (it may run inside a connection's internal lock); synchronous subscribers must not block either.
/// </summary>
internal sealed class EventHub(ILogger logger) {
    private readonly Lock _sync = new();
    private Channel<RailwayEvent>[] _readers = [];
    private bool _completed;

    public event EventHandler<RailwayEvent>? EventRaised;

    public int ReaderCount {
        get { lock (_sync) return _readers.Length; }
    }

    public void Publish(object sender, RailwayEvent e) {
        var handlers = EventRaised;
        if (handlers is not null) {
            foreach (var handler in handlers.GetInvocationList().Cast<EventHandler<RailwayEvent>>()) {
                try {
                    handler(sender, e);
                } catch (Exception ex) {
                    logger.Error(ex, "Railway event subscriber threw handling {Event}", e.GetType().Name);
                }
            }
        }

        Channel<RailwayEvent>[] readers;
        lock (_sync) readers = _readers;
        foreach (var reader in readers) reader.Writer.TryWrite(e);
    }

    /// <summary>
    /// Subscribes now (at the call, not at first iteration) so no event published after this call is missed.
    /// The reader is removed when its enumeration ends, is cancelled, or is disposed.
    /// </summary>
    public IAsyncEnumerable<RailwayEvent> Subscribe(CancellationToken ct) {
        var channel = Channel.CreateUnbounded<RailwayEvent>(new UnboundedChannelOptions { SingleReader = true });
        lock (_sync) {
            if (_completed) channel.Writer.TryComplete();
            else _readers = [.._readers, channel];
        }
        // Also covers a reader cancelled before it is ever enumerated (the iterator's finally would never run).
        // Only unlists it: completing the channel here could end a running enumeration normally instead of cancelled.
        var registration = ct.CanBeCanceled ? ct.Register(() => Unlist(channel)) : default;
        return ReadAsync(channel, registration, ct);
    }

    private async IAsyncEnumerable<RailwayEvent> ReadAsync(Channel<RailwayEvent> channel, CancellationTokenRegistration registration,
        [EnumeratorCancellation] CancellationToken ct) {
        try {
            await foreach (var e in channel.Reader.ReadAllAsync(ct).ConfigureAwait(false)) yield return e;
        } finally {
            await registration.DisposeAsync().ConfigureAwait(false);
            Unlist(channel);
            channel.Writer.TryComplete();
        }
    }

    private void Unlist(Channel<RailwayEvent> channel) {
        lock (_sync) _readers = _readers.Where(r => r != channel).ToArray();
    }

    /// <summary>Ends every reader's enumeration; later subscribers get an empty sequence.</summary>
    public void Complete() {
        Channel<RailwayEvent>[] readers;
        lock (_sync) {
            _completed = true;
            readers = _readers;
            _readers = [];
        }
        foreach (var reader in readers) reader.Writer.TryComplete();
    }
}
