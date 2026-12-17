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
    /// <summary>Names this run of the server: its event numbers start from 1 under it, and continue across restarts and switches.</summary>
    public string Run { get; } = Guid.NewGuid().ToString("N");

    /// <summary>The response header that carries <see cref="Current"/> as it was when the reply was sent.</summary>
    public const string Header = "X-Dcc-Seq";

    /// <summary>How many of the latest events <see cref="History"/> keeps.</summary>
    public const int HistoryCapacity = 2000;

    private readonly ConfigStore _store;
    private readonly ConditionalWeakTable<RailwayEvent, StrongBox<long>> _numbers = new();
    private readonly Lock _gate = new();
    private RailwayService? _service;
    private long _last;

    // The latest events with their numbers, oldest first: a ring of HistoryCapacity under its own leaf lock. The publish
    // handler only stores the event; it is serialised when read.
    private readonly (long Seq, RailwayEvent Event)[] _history = new (long, RailwayEvent)[HistoryCapacity];
    private readonly Lock _historyGate = new();
    private int _historyStart, _historyCount;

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

    private void OnEvent(object? sender, RailwayEvent e) {
        lock (_historyGate) {
            // Numbered under the history's lock, so the ring is in number order.
            var seq = Interlocked.Increment(ref _last);
            _numbers.AddOrUpdate(e, new StrongBox<long>(seq));
            var at = (_historyStart + _historyCount) % HistoryCapacity;
            _history[at] = (seq, e);
            if (_historyCount < HistoryCapacity) _historyCount++;
            else _historyStart = (_historyStart + 1) % HistoryCapacity;
        }
    }

    /// <summary>
    /// The kept events: those numbered after <paramref name="since"/> (the first <paramref name="limit"/> of them), or with
    /// <paramref name="since"/> null the latest <paramref name="limit"/>; in number order. <c>Latest</c> is <see cref="Current"/>;
    /// <c>Oldest</c> the number of the oldest kept (0 when none); <c>Missed</c> is true when events after <paramref name="since"/>
    /// are no longer kept.
    /// </summary>
    public (long Latest, long Oldest, bool Missed, IReadOnlyList<(long Seq, RailwayEvent Event)> Events) History(long? since, int limit) {
        lock (_historyGate) {
            var kept = new List<(long Seq, RailwayEvent Event)>(_historyCount);
            for (var i = 0; i < _historyCount; i++) kept.Add(_history[(_historyStart + i) % HistoryCapacity]);
            var oldest = kept.Count > 0 ? kept[0].Seq : 0;
            var latest = Current;
            IReadOnlyList<(long, RailwayEvent)> events = since is { } after
                ? kept.Where(k => k.Seq > after).Take(limit).ToList()
                : kept.Skip(Math.Max(0, kept.Count - limit)).ToList();
            var missed = since is { } s && kept.Count > 0 && s < oldest - 1;
            return (latest, oldest, missed, events);
        }
    }

    public void Dispose() {
        _store.ServiceReplaced -= OnServiceReplaced;
        lock (_gate) {
            if (_service is { } s) s.EventRaised -= OnEvent;
            _service = null;
        }
    }
}
