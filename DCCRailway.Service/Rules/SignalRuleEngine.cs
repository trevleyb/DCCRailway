using System.Threading.Channels;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Config;
using ILogger = Serilog.ILogger;

namespace DCCRailway.Service.Rules;

/// <summary>The rule that chose a mast's aspect: its book (the one defining the pattern), pattern and line.
/// <see cref="Line"/> is null when no rule matched, so the mast shows its book's stop aspect.</summary>
public sealed record SignalReason(string Book, string Pattern, int? Line);

/// <summary>
/// Why a mast shows what it shows. <see cref="Aspect"/> is the aspect the engine wants (null when it wants none yet);
/// <see cref="InStep"/> is false when that aspect hasn't reached the hardware. <see cref="Slots"/> maps each slot to
/// "id = value" as last read (e.g. "B = occupied", "tortoise-1 = normal", "B-east = Stop", "B = unknown").
/// </summary>
public sealed record SignalExplanation(string Mast, string? Aspect, bool Held, bool InStep,
    SignalReason? Reason, IReadOnlyDictionary<string, string> Slots);

/// <summary>The current block and turnout state the rules read (the service's state store).</summary>
public interface IRuleInputs {
    /// <summary>True occupied, false clear, null unknown.</summary>
    bool? Block(string blockId);

    /// <summary><see cref="DCCTurnoutState.Closed"/> is normal, <see cref="DCCTurnoutState.Thrown"/> thrown; anything else is unknown.</summary>
    DCCTurnoutState Turnout(string turnoutId);
}

/// <summary>
/// Drives rule-driven masts from block, turnout and signal state through their rule books, and holds masts set by hand.
/// </summary>
/// <remarks>
/// <see cref="Notify"/>, <see cref="Hold"/> and <see cref="Release"/> only enqueue (they may be called from connection
/// threads under a lock). A single worker drains everything queued and runs one pass: it re-evaluates the masts that
/// bind a changed entity, plus everything that reads them, in dependency order, then sends the masts whose aspect
/// changed (or that are out of step) concurrently. The state lock is held only for quick reads and writes, never
/// across <c>setMast</c>.
/// </remarks>
internal sealed class SignalRuleEngine : IAsyncDisposable {
    private const string Unknown = "unknown";

    private abstract record Work;
    private sealed record Changed(string Id) : Work;
    private sealed record Connected(string Connection) : Work;
    private sealed record HoldWork(string Mast, string Aspect) : Work;
    private sealed record ReleaseWork(string Mast) : Work;
    private sealed record StartWork(TaskCompletionSource Done) : Work;

    /// <summary>Per-mast state; read and written only under <see cref="_lock"/>.</summary>
    private sealed class MastState(MastConfig config, ResolvedBook? book, int order) {
        public MastConfig Config { get; } = config;
        public ResolvedBook? Book { get; } = book;
        public int Order { get; } = order;
        public bool RuleDriven => Config.Rules != null;
        public HashSet<string> Connections { get; } = config.Heads.Select(h => h.Connection).ToHashSet(StringComparer.Ordinal);
        public string? Wanted;
        public bool Held;
        public SignalReason? Reason;
        public IReadOnlyDictionary<string, string> Slots = new Dictionary<string, string>();
        /// <summary>What last reached the hardware; null when unknown (never sent, or the last send failed).</summary>
        public (string Aspect, bool Held)? Sent;
        public bool InStep => Wanted == null || Sent == (Wanted, Held);
    }

    private readonly IRuleInputs _inputs;
    private readonly Func<string, string, SignalReason?, bool, CancellationToken, Task> _setMast;
    private readonly ILogger _logger;
    private readonly Dictionary<string, MastState> _masts = new(StringComparer.Ordinal);
    private readonly List<MastState> _ordered = [];                                                      // config order
    private readonly Dictionary<string, List<string>> _bindersOf = new(StringComparer.Ordinal);          // entity id → masts binding it
    private readonly Dictionary<string, List<string>> _readersOf = new(StringComparer.Ordinal);          // mast → masts reading it
    private readonly object _lock = new();
    private readonly Channel<Work> _queue = Channel.CreateUnbounded<Work>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _stop = new();
    private TaskCompletionSource _idle = NewSignal();
    private int _pending;
    private Task? _worker;
    private int _started;

    public SignalRuleEngine(RailwayConfig config, RuleLibrary library, IRuleInputs inputs,
        Func<string, string, SignalReason?, bool, CancellationToken, Task> setMast, ILogger logger) {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(setMast);
        ArgumentNullException.ThrowIfNull(logger);
        _inputs = inputs;
        _setMast = setMast;
        _logger = logger;

        var dependencies = SignalDependencies.Build(config, library);
        var order = TopologicalOrder(config.Signals, dependencies);
        foreach (var mast in config.Signals) {
            if (_masts.ContainsKey(mast.Id)) continue;
            var state = new MastState(mast, SignalDependencies.BookOf(mast, library), order[mast.Id]);
            _masts[mast.Id] = state;
            _ordered.Add(state);
            foreach (var (key, id) in mast.Rules ?? new Dictionary<string, string>()) {
                if (key == MastConfig.PatternKey) continue;
                Add(_bindersOf, id, mast.Id);
            }
        }

        foreach (var (mast, reads) in dependencies)
            foreach (var read in reads) Add(_readersOf, read, mast);
    }

    /// <summary>Queues re-evaluation for <see cref="BlockChanged"/> and <see cref="TurnoutPositionChanged"/>, and a resend of
    /// out-of-step masts for <see cref="ConnectionStateChanged"/> to Connected. Other events are ignored. Never blocks.</summary>
    public void Notify(RailwayEvent e) {
        switch (e) {
            case BlockChanged b: Enqueue(new Changed(b.BlockId)); break;
            case TurnoutPositionChanged t: Enqueue(new Changed(t.TurnoutId)); break;
            case ConnectionStateChanged { State: ConnectionState.Connected } c: Enqueue(new Connected(c.Connection)); break;
        }
    }

    /// <summary>Holds <paramref name="mast"/> at <paramref name="aspect"/> until <see cref="Release"/>; its dependants read it.</summary>
    /// <exception cref="UnknownEntityException">unknown mast, or an aspect its rule book doesn't have.</exception>
    public void Hold(string mast, string aspect) {
        ArgumentNullException.ThrowIfNull(aspect);
        var state = Find(mast);
        var name = aspect;
        if (state.Book != null)
            name = state.Book.CanonicalAspect(aspect)
                   ?? throw new UnknownEntityException($"signal '{mast}' has no aspect '{aspect}' (book '{state.Book.Name}')");
        Enqueue(new HoldWork(state.Config.Id, name));
    }

    /// <summary>Returns <paramref name="mast"/> to its rules; it and its dependants are re-evaluated. A mast without rules stays as set.</summary>
    /// <exception cref="UnknownEntityException">unknown mast.</exception>
    public void Release(string mast) => Enqueue(new ReleaseWork(Find(mast).Config.Id));

    /// <summary>Starts the worker; evaluates and sets every rule-driven mast once. Completes when they have been sent.</summary>
    public async Task StartAsync(CancellationToken ct) {
        if (Interlocked.Exchange(ref _started, 1) != 0) throw new InvalidOperationException("the signal rule engine is already started");
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Enqueue(new StartWork(done));
        _worker = Task.Run(() => RunAsync(_stop.Token));
        await done.Task.WaitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Completes once everything queued so far has been processed and the worker is idle.</summary>
    public async Task WhenIdleAsync() {
        while (true) {
            var signal = Volatile.Read(ref _idle);
            if (Volatile.Read(ref _pending) == 0) return;
            await signal.Task.ConfigureAwait(false);
        }
    }

    /// <exception cref="UnknownEntityException">unknown mast.</exception>
    public SignalExplanation Explain(string mast) {
        var state = Find(mast);
        lock (_lock) return Snapshot(state);
    }

    /// <summary>Every mast, in config order.</summary>
    public IReadOnlyList<SignalExplanation> All() {
        lock (_lock) return _ordered.Select(Snapshot).ToList();
    }

    public async ValueTask DisposeAsync() {
        _queue.Writer.TryComplete();
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_worker != null) {
            try {
                await _worker.ConfigureAwait(false);
            } catch (OperationCanceledException) { }
        }
        _stop.Dispose();
    }

    private MastState Find(string mast) {
        ArgumentNullException.ThrowIfNull(mast);
        return _masts.TryGetValue(mast, out var state) ? state : throw new UnknownEntityException($"no signal called '{mast}'");
    }

    private static SignalExplanation Snapshot(MastState s) => new(s.Config.Id, s.Wanted, s.Held, s.InStep, s.Reason, s.Slots);

    private void Enqueue(Work work) {
        Interlocked.Increment(ref _pending);
        if (!_queue.Writer.TryWrite(work)) Interlocked.Decrement(ref _pending);     // disposed
    }

    private async Task RunAsync(CancellationToken ct) {
        var reader = _queue.Reader;
        while (await reader.WaitToReadAsync(ct).ConfigureAwait(false)) {
            var batch = new List<Work>();
            while (reader.TryRead(out var work)) batch.Add(work);
            try {
                await PassAsync(batch, ct).ConfigureAwait(false);
            } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
                throw;
            } catch (Exception ex) {
                _logger.Error(ex, "signal rules: pass failed");
            } finally {
                foreach (var start in batch.OfType<StartWork>()) start.Done.TrySetResult();
                Interlocked.Add(ref _pending, -batch.Count);
                Interlocked.Exchange(ref _idle, NewSignal()).TrySetResult();
            }
        }
    }

    /// <summary>One pass over a batch of queued work: apply holds, evaluate the affected masts in dependency order, send.</summary>
    private async Task PassAsync(List<Work> batch, CancellationToken ct) {
        var direct = new HashSet<string>(StringComparer.Ordinal);
        var resendOn = new HashSet<string>(StringComparer.Ordinal);
        var start = false;
        lock (_lock) {
            foreach (var work in batch) {
                switch (work) {
                    case Changed c when _bindersOf.TryGetValue(c.Id, out var binders):
                        direct.UnionWith(binders);
                        break;
                    case Connected c:
                        resendOn.Add(c.Connection);
                        break;
                    case HoldWork h:
                        var held = _masts[h.Mast];
                        held.Held = true;
                        held.Wanted = h.Aspect;
                        held.Reason = null;
                        direct.Add(h.Mast);
                        break;
                    case ReleaseWork r when _masts[r.Mast].RuleDriven:
                        _masts[r.Mast].Held = false;
                        direct.Add(r.Mast);
                        break;
                    case StartWork:
                        start = true;
                        break;
                }
            }
        }

        // At start every rule-driven mast is evaluated; anything queued before it (holds) is applied in the same pass.
        if (start) direct.UnionWith(_ordered.Where(m => m.RuleDriven).Select(m => m.Config.Id));
        var affected = WithReaders(direct);
        affected.Sort((a, b) => a.Order.CompareTo(b.Order));

        // Evaluate in dependency order, so each mast reads the aspects its signals want after this pass.
        var send = new List<MastState>();
        foreach (var mast in affected) {
            if (mast.RuleDriven) {
                bool held;
                lock (_lock) held = mast.Held;
                if (!held) Evaluate(mast);
            }

            lock (_lock) {
                if (!mast.InStep) send.Add(mast);
            }
        }

        if (resendOn.Count > 0) {
            lock (_lock) {
                send.AddRange(_ordered.Where(m => !m.InStep && m.Connections.Overlaps(resendOn) && !send.Contains(m)));
            }
        }

        await Task.WhenAll(send.Select(m => SendAsync(m, ct))).ConfigureAwait(false);
    }

    /// <summary>The masts in <paramref name="direct"/> plus everything that reads them, directly or through other masts.</summary>
    private List<MastState> WithReaders(HashSet<string> direct) {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var stack = new Stack<string>(direct);
        while (stack.TryPop(out var id)) {
            if (!seen.Add(id)) continue;
            if (_readersOf.TryGetValue(id, out var readers))
                foreach (var reader in readers) stack.Push(reader);
        }

        return seen.Select(id => _masts[id]).ToList();
    }

    /// <summary>Sets the mast's wanted aspect from its rules. Any failure gives its book's stop aspect (no reason) and is logged.</summary>
    private void Evaluate(MastState mast) {
        string? wanted;
        SignalReason? reason = null;
        var slots = new Dictionary<string, string>(StringComparer.Ordinal);
        try {
            var book = mast.Book ?? throw new InvalidOperationException($"system '{mast.Config.System}' is not a rule book");
            var rules = mast.Config.Rules!;
            var patternName = rules.TryGetValue(MastConfig.PatternKey, out var p) ? p : throw new InvalidOperationException("rules have no pattern");
            var pattern = book.Patterns.TryGetValue(patternName, out var found)
                ? found
                : throw new InvalidOperationException($"pattern '{patternName}' is not in book '{book.Name}'");

            var values = new Dictionary<string, SlotValue>(StringComparer.Ordinal);
            foreach (var (slot, kind) in pattern.Slots) {
                if (!rules.TryGetValue(slot, out var id)) throw new InvalidOperationException($"slot '{slot}' is not bound");
                var value = kind switch {
                    SlotKind.Block   => BlockValue(id),
                    SlotKind.Turnout => TurnoutValue(id),
                    _                => SignalValue(id)
                };
                values[slot] = new SlotValue(kind, value);
                slots[slot] = $"{id} = {value ?? Unknown}";
            }

            // Signal slots always carry a value, so the evaluator's own fallback for unknown signals never decides.
            var outcome = RuleEvaluator.Evaluate(pattern, book, s => values[s], s => values[s].Value!);
            wanted = outcome.Aspect;
            reason = new SignalReason(pattern.Book, pattern.Name, outcome.Rule?.Line);
        } catch (Exception ex) {
            wanted = mast.Book?.StopAspect;
            _logger.Error(ex, "signal rules: signal '{Mast}' can't be evaluated; showing {Aspect}", mast.Config.Id, wanted ?? "nothing");
        }

        lock (_lock) {
            if (wanted != null) mast.Wanted = wanted;
            mast.Reason = reason;
            mast.Slots = slots;
        }
    }

    private string? BlockValue(string id) => _inputs.Block(id) switch {
        true  => SlotWords.Occupied,
        false => SlotWords.Clear,
        null  => null
    };

    private string? TurnoutValue(string id) => _inputs.Turnout(id) switch {
        DCCTurnoutState.Closed => SlotWords.Normal,
        DCCTurnoutState.Thrown => SlotWords.Thrown,
        _                      => null
    };

    /// <summary>The aspect the bound mast wants, or its own book's stop aspect if it wants none yet.</summary>
    private string SignalValue(string id) {
        if (!_masts.TryGetValue(id, out var other)) throw new InvalidOperationException($"'{id}' is not a signal");
        lock (_lock) {
            return other.Wanted ?? other.Book?.StopAspect
                   ?? throw new InvalidOperationException($"signal '{id}' has no aspect yet and its system '{other.Config.System}' is not a rule book");
        }
    }

    private async Task SendAsync(MastState mast, CancellationToken ct) {
        string aspect;
        bool held;
        SignalReason? reason;
        lock (_lock) {
            if (mast.Wanted == null) return;
            (aspect, held, reason) = (mast.Wanted, mast.Held, mast.Reason);
        }

        try {
            await _setMast(mast.Config.Id, aspect, reason, held, ct).ConfigureAwait(false);
            lock (_lock) mast.Sent = (aspect, held);
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            throw;
        } catch (Exception ex) {
            lock (_lock) mast.Sent = null;
            _logger.Warning(ex, "signal rules: can't set signal '{Mast}' to {Aspect}; will resend when its connection is back", mast.Config.Id, aspect);
        }
    }

    /// <summary>Each mast's position in an order where every mast comes after the masts it reads (the graph has no loops).</summary>
    private static Dictionary<string, int> TopologicalOrder(IEnumerable<MastConfig> masts, IReadOnlyDictionary<string, IReadOnlyList<string>> dependencies) {
        var order = new Dictionary<string, int>(StringComparer.Ordinal);
        var visiting = new HashSet<string>(StringComparer.Ordinal);

        void Visit(string id) {
            if (order.ContainsKey(id) || !visiting.Add(id)) return;     // done, or a loop (config check rejects those)
            if (dependencies.TryGetValue(id, out var reads))
                foreach (var read in reads) Visit(read);
            visiting.Remove(id);
            order[id] = order.Count;
        }

        foreach (var mast in masts) Visit(mast.Id);
        return order;
    }

    private static void Add(Dictionary<string, List<string>> map, string key, string value) {
        if (!map.TryGetValue(key, out var list)) map[key] = list = [];
        if (!list.Contains(value)) list.Add(value);
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
