using System.Runtime.CompilerServices;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Server.Endpoints;

/// <summary>
/// Numbers the railway's events, one server-wide sequence that keeps rising across restarts. An event is numbered when the
/// service publishes it, after its state is stored, so a snapshot that reads <see cref="Current"/> before its state holds every
/// event numbered up to it (and maybe some after: applying an event twice changes nothing). The stream sends each event with
/// its number; every snapshot and reply carries <see cref="Current"/>, so a client knows when it has seen what a reply did.
/// </summary>
/// <remarks>The <see cref="RailwayService.EventRaised"/> handler only numbers: a counter and a table entry, no lock of the railway's.</remarks>
public sealed class EventSequence : IDisposable {
    /// <summary>The response header that carries <see cref="Current"/> as it was when the reply was sent.</summary>
    public const string Header = "X-Dcc-Seq";

    private readonly ConfigStore _store;
    private readonly ConditionalWeakTable<RailwayEvent, StrongBox<long>> _numbers = new();
    private readonly Lock _gate = new();
    private RailwayService? _service;
    private long _last;

    public EventSequence(ConfigStore store) {
        _store = store;
        store.ServiceReplaced += OnServiceReplaced;
        Follow(store.Service);
    }

    /// <summary>The number of the last event numbered.</summary>
    public long Current => Interlocked.Read(ref _last);

    /// <summary>The number given to <paramref name="e"/>; null for an event published before this sequence followed its service.</summary>
    public long? NumberOf(RailwayEvent e) => _numbers.TryGetValue(e, out var box) ? box.Value : null;

    /// <summary>The store's snapshot, carrying the number read before its state.</summary>
    public RailwaySnapshot Snapshot() {
        var seq = Current;
        return RailwaySnapshots.Of(_store) with { Seq = seq };
    }

    private void OnServiceReplaced(object? sender, RailwayService next) => Follow(next);

    private void Follow(RailwayService next) {
        lock (_gate) {
            if (ReferenceEquals(next, _service)) return;
            if (_service is { } old) old.EventRaised -= OnEvent;
            _service = next;
            next.EventRaised += OnEvent;
        }
    }

    private void OnEvent(object? sender, RailwayEvent e) => _numbers.AddOrUpdate(e, new StrongBox<long>(Interlocked.Increment(ref _last)));

    public void Dispose() {
        _store.ServiceReplaced -= OnServiceReplaced;
        lock (_gate) {
            if (_service is { } s) s.EventRaised -= OnEvent;
            _service = null;
        }
    }
}
