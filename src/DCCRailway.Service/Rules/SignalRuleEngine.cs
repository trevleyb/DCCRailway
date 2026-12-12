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
/// <see cref="Error"/> is why the mast's last evaluation failed (it then shows its book's stop aspect), or null.
/// </summary>
public sealed record SignalExplanation(string Mast, string? Aspect, bool Held, bool InStep,
    SignalReason? Reason, IReadOnlyDictionary<string, string> Slots, string? Error = null);

/// <summary>
/// A mast's engine state carried from one build to the next (<see cref="SignalRuleEngine.ExportMasts"/>,
/// <see cref="SignalRuleEngine.Carry"/>): the aspect it wants, whether it is held, and what last reached the hardware.
/// </summary>
public sealed record CarriedMast(string? Wanted, bool Held, (string Aspect, bool Held)? Sent);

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
/// <para>
/// A signal slot reads the bound mast's wanted aspect only while that mast is in step (what it wants has reached the
/// hardware); otherwise (not yet sent, send failed, connection lost) it reads the bound mast's book stop aspect, as a
/// dark or stale signal is taken as its most restrictive indication. So a change towards stop still settles a chain in
/// one pass, while a change away from stop moves back one signal per send. Whenever a mast comes into step (a send
/// succeeds) the masts that read it are queued for re-evaluation; when one drops out of step without being
/// re-evaluated (its connection is lost) they are re-evaluated in that same pass.
/// </para>
/// </remarks>
internal sealed class SignalRuleEngine : IAsyncDisposable {
    private const string Unknown = "unknown";

    private abstract record Work;
    private sealed record Changed(string Id) : Work;
    private sealed record Connected(string Connection) : Work;
    private sealed record Lost(string Connection) : Work;
    /// <summary><see cref="Done"/> (optional) completes when the pass that applied it has sent the mast, or with that send's failure.</summary>
    private sealed record HoldWork(string Mast, string Aspect, TaskCompletionSource? Done = null) : Work;
    private sealed record ReleaseWork(string Mast, TaskCompletionSource? Done = null) : Work;
    private sealed record StartWork(TaskCompletionSource Done) : Work;
    /// <summary>Re-evaluate the masts that read <see cref="Mast"/> (it came into step).</summary>
    private sealed record Reread(string Mast) : Work;

    /// <summary>Per-mast state; read and written only under <see cref="_lock"/>.</summary>
    private sealed class MastState(MastConfig config, ResolvedBook? book, int order) {
        public MastConfig Config { get; } = config;
        public ResolvedBook? Book { get; } = book;
        public int Order { get; } = order;
        public bool RuleDriven => Config.Rules != null;
        public HashSet<string> Connections { get; } = config.Heads.Select(h => h.Connection).ToHashSet(StringComparer.OrdinalIgnoreCase);
        public string? Wanted;
        public bool Held;
        public SignalReason? Reason;
        public IReadOnlyDictionary<string, string> Slots = new Dictionary<string, string>();
        /// <summary>Why the last evaluation failed; null after a successful one.</summary>
        public string? Error;
        /// <summary>What last reached the hardware; null when unknown (never sent, or the last send failed).</summary>
        public (string Aspect, bool Held)? Sent;
        public bool InStep => Wanted == null || Sent == (Wanted, Held);
    }

    private readonly IRuleInputs _inputs;
    private readonly Func<string, string, SignalReason?, bool, CancellationToken, Task> _setMast;
    private readonly Action<SignalStateChanged>? _announce;
    private readonly ILogger _logger;
    private readonly Dictionary<string, MastState> _masts = new(StringComparer.Ordinal);
    private readonly List<MastState> _ordered = [];                                                      // config order
    private readonly Dictionary<string, (string? Wanted, bool Held, bool InStep)> _announced = new(StringComparer.Ordinal); // under _lock
    private readonly Dictionary<string, List<string>> _bindersOf = new(StringComparer.Ordinal);          // entity id → masts binding it
    private readonly Dictionary<string, List<string>> _readersOf = new(StringComparer.Ordinal);          // mast → masts reading it
    private readonly object _lock = new();
    private readonly Channel<Work> _queue = Channel.CreateUnbounded<Work>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _stop = new();
    private TaskCompletionSource _idle = NewSignal();
    private int _pending;
    private Task? _worker;
    private int _started;
    private int _disposed;

    /// <param name="carried">State from a previous build, by mast id (see <see cref="Carry"/>). A carried mast starts with
    /// its wanted aspect, hold and last sent aspect, so the start pass sends it only if its evaluated aspect differs; a hold
    /// on an aspect its book no longer has is dropped (logged).</param>
    /// <param name="announce">Told, after each pass and outside the engine's lock, of every mast whose wanted aspect, hold or
    /// in-step state changed in it (as <see cref="All"/> reports them).</param>
    public SignalRuleEngine(RailwayConfig config, RuleLibrary library, IRuleInputs inputs,
        Func<string, string, SignalReason?, bool, CancellationToken, Task> setMast, ILogger logger,
        IReadOnlyDictionary<string, CarriedMast>? carried = null, Action<SignalStateChanged>? announce = null) {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(setMast);
        ArgumentNullException.ThrowIfNull(logger);
        _inputs = inputs;
        _setMast = setMast;
        _announce = announce;
        _logger = logger;

        var dependencies = SignalDependencies.Build(config, library);
        var order = TopologicalOrder(config.Signals, dependencies);
        foreach (var mast in config.Signals) {
            if (_masts.ContainsKey(mast.Id)) continue;
            var state = new MastState(mast, SignalDependencies.BookOf(mast, library), order[mast.Id]);
            if (carried?.TryGetValue(mast.Id, out var c) == true) Restore(state, c);
            _masts[mast.Id] = state;
            _ordered.Add(state);
            foreach (var (key, id) in mast.Rules ?? new Dictionary<string, string>()) {
                if (key == MastConfig.PatternKey) continue;
                Add(_bindersOf, id, mast.Id);
            }
        }

        foreach (var (mast, reads) in dependencies)
            foreach (var read in reads) Add(_readersOf, read, mast);
        foreach (var m in _ordered) _announced[m.Config.Id] = Announced(m);
    }

    private static (string? Wanted, bool Held, bool InStep) Announced(MastState m) => (m.Wanted, m.Held || !m.RuleDriven, m.InStep);

    /// <summary>Tells <see cref="_announce"/> of each mast whose announced state changed since it was last told. Never throws.</summary>
    private void Announce() {
        if (_announce == null) return;
        var changes = new List<SignalStateChanged>();
        lock (_lock) {
            foreach (var m in _ordered) {
                var now = Announced(m);
                if (_announced.TryGetValue(m.Config.Id, out var was) && was == now) continue;
                _announced[m.Config.Id] = now;
                changes.Add(new SignalStateChanged(m.Config.Id, now.Wanted, now.Held, now.InStep) { EntityId = m.Config.Id });
            }
        }
        foreach (var change in changes) {
            try {
                _announce(change);
            } catch (Exception ex) {
                _logger.Error(ex, "signal rules: announcing signal '{Mast}' failed", change.MastId);
            }
        }
    }

    private void Restore(MastState state, CarriedMast carried) {
        (state.Wanted, state.Held, state.Sent) = (carried.Wanted, carried.Held, carried.Sent);
        if (!carried.Held || state.Book == null || carried.Wanted is not { } aspect) return;
        if (state.Book.CanonicalAspect(aspect) is { } name) {
            state.Wanted = name;
            return;
        }
        _logger.Warning("signal rules: signal '{Mast}' was held at {Aspect}, which book '{Book}' doesn't have; it follows its rules",
            state.Config.Id, aspect, state.Book.Name);
        (state.Wanted, state.Held) = (null, false);
    }

    /// <summary>Every mast's state, by id, for <see cref="Carry"/>.</summary>
    public IReadOnlyDictionary<string, CarriedMast> ExportMasts() {
        lock (_lock) return _ordered.ToDictionary(m => m.Config.Id, m => new CarriedMast(m.Wanted, m.Held, m.Sent), StringComparer.Ordinal);
    }

    /// <summary>
    /// The state an engine built from <paramref name="next"/> starts with, by its ids. The systems are every signal system
    /// and every rule book as one (<see cref="ResolvedBook.ToSignalSystem"/>), as the mast controller is given them.
    /// <list type="bullet">
    /// <item>A mast the batch kept (<paramref name="identity"/>) whose config is unchanged once moved to the ids after the
    /// batch, with the same system aspects, keeps everything (under its new id).</item>
    /// <item>A mast whose rules alone changed keeps its hold (with the held aspect) and what was last sent: it keeps its
    /// driver, so an unchanged outcome isn't resent.</item>
    /// <item>A mast whose driver changes (<see cref="ConfigCompare.SameDriver"/> is false: heads, addressing, system, or
    /// the system's aspects) keeps only its hold; nothing counts as sent, so it is resent by the start pass.</item>
    /// </list>
    /// The engine drops a hold its book can't show. New and removed masts carry nothing.
    /// </summary>
    public static IReadOnlyDictionary<string, CarriedMast> Carry(IReadOnlyDictionary<string, CarriedMast> exported,
        IEnumerable<MastConfig> previous, IEnumerable<SignalSystemConfig> previousSystems,
        IEnumerable<MastConfig> next, IEnumerable<SignalSystemConfig> nextSystems, IdentityMap identity) {
        ArgumentNullException.ThrowIfNull(exported);
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(previousSystems);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(nextSystems);
        ArgumentNullException.ThrowIfNull(identity);
        var oldSystems = Systems(previousSystems);
        var newSystems = Systems(nextSystems);
        var before = new Dictionary<string, MastConfig>(StringComparer.Ordinal);
        foreach (var m in previous) before.TryAdd(m.Id, m);
        var carried = new Dictionary<string, CarriedMast>(StringComparer.Ordinal);
        foreach (var m in next) {
            if (identity.OldId(ConfigKind.Signals, m.Id) is not { } was || !before.TryGetValue(was, out var old)
                || !exported.TryGetValue(old.Id, out var state)) continue;
            var sameDriver = ConfigCompare.SameDriver(old, oldSystems.GetValueOrDefault(old.System), m, newSystems.GetValueOrDefault(m.System), identity);
            var held = state.Held ? state.Wanted : null;
            carried.TryAdd(m.Id, !sameDriver ? new CarriedMast(held, state.Held, null)
                : ConfigCompare.SameMast(ConfigCompare.Renamed(old, identity), m) ? state
                : new CarriedMast(held, state.Held, state.Sent));
        }
        return carried;
    }

    private static Dictionary<string, SignalSystemConfig> Systems(IEnumerable<SignalSystemConfig> systems) {
        var byId = new Dictionary<string, SignalSystemConfig>(StringComparer.Ordinal);
        foreach (var s in systems) byId.TryAdd(s.Id, s);
        return byId;
    }

    /// <summary>Queues re-evaluation for <see cref="BlockChanged"/> and <see cref="TurnoutPositionChanged"/>. A
    /// <see cref="ConnectionStateChanged"/> to Faulted or Disconnected marks every mast on that connection out of step
    /// (the hardware may lose state while it is gone); one to Connected resends the out-of-step masts on it, held masts
    /// with their held aspect. Other events are ignored. Never blocks.</summary>
    public void Notify(RailwayEvent e) {
        switch (e) {
            case BlockChanged b: Enqueue(new Changed(b.BlockId)); break;
            case TurnoutPositionChanged t: Enqueue(new Changed(t.TurnoutId)); break;
            case ConnectionStateChanged { State: ConnectionState.Connected } c: Enqueue(new Connected(c.Connection)); break;
            case ConnectionStateChanged { State: ConnectionState.Faulted or ConnectionState.Disconnected } c: Enqueue(new Lost(c.Connection)); break;
        }
    }

    /// <summary>Holds <paramref name="mast"/> at <paramref name="aspect"/> until <see cref="Release"/>; its dependants read it.</summary>
    /// <exception cref="UnknownEntityException">unknown mast, or an aspect its rule book doesn't have.</exception>
    public void Hold(string mast, string aspect) => Enqueue(NewHold(mast, aspect, null));

    /// <summary>
    /// <see cref="Hold"/>, completing when the pass that applies it has sent the mast (at once if it already shows that
    /// aspect, held), or failing with that send's exception; the hold is kept either way. A hold queued before
    /// <see cref="StartAsync"/> completes in the start pass. <paramref name="ct"/> stops the wait, not the hold.
    /// </summary>
    /// <exception cref="UnknownEntityException">unknown mast, or an aspect its rule book doesn't have (thrown at once).</exception>
    /// <exception cref="ObjectDisposedException">the engine has been disposed (also when it is disposed before the send).</exception>
    public Task HoldAsync(string mast, string aspect, CancellationToken ct) {
        var done = NewSignal();
        return Enqueued(NewHold(mast, aspect, done), done, ct);
    }

    /// <summary>Returns <paramref name="mast"/> to its rules; it and its dependants are re-evaluated. A mast without rules stays as set.</summary>
    /// <exception cref="UnknownEntityException">unknown mast.</exception>
    public void Release(string mast) => Enqueue(new ReleaseWork(Find(mast).Config.Id));

    /// <summary><see cref="Release"/>, completing as <see cref="HoldAsync"/> does once the mast has been re-evaluated and sent.</summary>
    /// <exception cref="UnknownEntityException">unknown mast (thrown at once).</exception>
    /// <exception cref="ObjectDisposedException">the engine has been disposed.</exception>
    public Task ReleaseAsync(string mast, CancellationToken ct) {
        var done = NewSignal();
        return Enqueued(new ReleaseWork(Find(mast).Config.Id, done), done, ct);
    }

    private HoldWork NewHold(string mast, string aspect, TaskCompletionSource? done) {
        ArgumentNullException.ThrowIfNull(aspect);
        var state = Find(mast);
        var name = aspect;
        if (state.Book != null)
            name = state.Book.CanonicalAspect(aspect)
                   ?? throw new UnknownEntityException($"signal '{mast}' has no aspect '{aspect}' (book '{state.Book.Name}')");
        return new HoldWork(state.Config.Id, name, done);
    }

    private Task Enqueued(Work work, TaskCompletionSource done, CancellationToken ct) {
        ObjectDisposedException.ThrowIf(!Enqueue(work), this);
        return done.Task.WaitAsync(ct);
    }

    /// <summary>Starts the worker; evaluates and sets every rule-driven mast once. Completes when they have been sent
    /// (masts that read others follow in later passes, as those come into step; see <see cref="WhenIdleAsync"/>).</summary>
    /// <exception cref="ObjectDisposedException">the engine has been disposed.</exception>
    public async Task StartAsync(CancellationToken ct) {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (Interlocked.Exchange(ref _started, 1) != 0) throw new InvalidOperationException("the signal rule engine is already started");
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ObjectDisposedException.ThrowIf(!Enqueue(new StartWork(done)), this);
        CancellationToken token;
        try {
            token = _stop.Token;
        } catch (ObjectDisposedException) {
            throw new ObjectDisposedException(nameof(SignalRuleEngine));
        }
        _worker = Task.Run(() => RunAsync(token));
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

    /// <summary>Every mast, in config order. A mast without rules always reads as held.</summary>
    public IReadOnlyList<SignalExplanation> All() {
        lock (_lock) return _ordered.Select(Snapshot).ToList();
    }

    /// <summary>Stops the worker. Work it hadn't taken yet is dropped; anything waiting on it fails with
    /// <see cref="ObjectDisposedException"/>. A second call does nothing.</summary>
    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _queue.Writer.TryComplete();
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_worker != null) {
            try {
                await _worker.ConfigureAwait(false);
            } catch (OperationCanceledException) { }
        }

        var dropped = new ObjectDisposedException(nameof(SignalRuleEngine));
        while (_queue.Reader.TryRead(out var work)) {
            Interlocked.Decrement(ref _pending);
            switch (work) {
                case StartWork start: start.Done.TrySetException(dropped); break;
                case HoldWork { Done: { } done }: done.TrySetException(dropped); break;
                case ReleaseWork { Done: { } done }: done.TrySetException(dropped); break;
            }
        }
        Interlocked.Exchange(ref _idle, NewSignal()).TrySetResult();
        _stop.Dispose();
    }

    private MastState Find(string mast) {
        ArgumentNullException.ThrowIfNull(mast);
        return _masts.TryGetValue(mast, out var state) ? state : throw new UnknownEntityException($"no signal called '{mast}'");
    }

    private static SignalExplanation Snapshot(MastState s) =>
        new(s.Config.Id, s.Wanted, s.Held || !s.RuleDriven, s.InStep, s.Reason, s.Slots, s.Error);

    /// <returns>false when the engine has been disposed (nothing is queued).</returns>
    private bool Enqueue(Work work) {
        Interlocked.Increment(ref _pending);
        if (_queue.Writer.TryWrite(work)) return true;
        Interlocked.Decrement(ref _pending);
        return false;
    }

    private async Task RunAsync(CancellationToken ct) {
        var reader = _queue.Reader;
        while (await reader.WaitToReadAsync(ct).ConfigureAwait(false)) {
            var batch = new List<Work>();
            while (reader.TryRead(out var work)) batch.Add(work);
            IReadOnlyDictionary<string, Exception>? failures = null;
            Exception? passError = null;
            try {
                failures = await PassAsync(batch, ct).ConfigureAwait(false);
            } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
                passError = new ObjectDisposedException(nameof(SignalRuleEngine));
                throw;
            } catch (Exception ex) {
                passError = ex;
                _logger.Error(ex, "signal rules: pass failed");
            } finally {
                Announce(); // before the waiters are released: one that sees its hold done also sees it announced
                foreach (var start in batch.OfType<StartWork>()) start.Done.TrySetResult();
                foreach (var work in batch) {
                    var (mast, done) = work switch {
                        HoldWork h    => (h.Mast, h.Done),
                        ReleaseWork r => (r.Mast, r.Done),
                        _             => (null, null)
                    };
                    if (done == null) continue;
                    var error = passError ?? failures?.GetValueOrDefault(mast!);
                    if (error != null) done.TrySetException(error);
                    else done.TrySetResult();
                }
                Interlocked.Add(ref _pending, -batch.Count);
                Interlocked.Exchange(ref _idle, NewSignal()).TrySetResult();
            }
        }
    }

    /// <summary>One pass over a batch of queued work: apply holds, evaluate the affected masts in dependency order, send.</summary>
    /// <returns>The masts whose send failed, with the failure.</returns>
    private async Task<IReadOnlyDictionary<string, Exception>> PassAsync(List<Work> batch, CancellationToken ct) {
        var direct = new HashSet<string>(StringComparer.Ordinal);
        var resendOn = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var start = false;
        lock (_lock) {
            foreach (var work in batch) {
                switch (work) {
                    case Changed c when _bindersOf.TryGetValue(c.Id, out var binders):
                        direct.UnionWith(binders);
                        break;
                    case Reread r when _readersOf.TryGetValue(r.Mast, out var readers):
                        direct.UnionWith(readers);
                        break;
                    case Connected c:
                        resendOn.Add(c.Connection);
                        break;
                    case Lost l:
                        // In batch order: a Connected later in the same batch resends these. A mast that was in step
                        // drops out of it: what reads it must now read stop.
                        foreach (var m in _ordered.Where(m => m.Connections.Contains(l.Connection))) {
                            if (m.Wanted != null && m.InStep && _readersOf.TryGetValue(m.Config.Id, out var lostReaders))
                                direct.UnionWith(lostReaders);
                            m.Sent = null;
                        }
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
        // A carried mast without rules that is out of step (its driver changed) is resent too.
        if (start) {
            lock (_lock) direct.UnionWith(_ordered.Where(m => m.RuleDriven || !m.InStep).Select(m => m.Config.Id));
        }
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

        var results = await Task.WhenAll(send.Select(async m => (Mast: m.Config.Id, Error: await SendAsync(m, ct).ConfigureAwait(false))))
            .ConfigureAwait(false);

        // Every mast sent here came into step (it was out of step to be sent): what reads it reads its aspect now.
        // Queued, not re-entered: the next pass of this worker does it. A failed send leaves it out of step, as it was.
        foreach (var (mast, error) in results)
            if (error == null && _readersOf.ContainsKey(mast)) Enqueue(new Reread(mast));

        return results.Where(r => r.Error != null).ToDictionary(r => r.Mast, r => r.Error!, StringComparer.Ordinal);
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

    /// <summary>Sets the mast's wanted aspect from its rules. Any failure gives its book's stop aspect (no reason) and is
    /// kept as the mast's error; it is logged when the mast starts failing or the message changes.</summary>
    private void Evaluate(MastState mast) {
        string? wanted;
        SignalReason? reason = null;
        string? error = null;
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
            error = ex.Message;
            bool already;
            lock (_lock) already = mast.Error == error;
            if (!already)
                _logger.Error(ex, "signal rules: signal '{Mast}' can't be evaluated; showing {Aspect}", mast.Config.Id, wanted ?? "nothing");
        }

        lock (_lock) {
            if (wanted != null) mast.Wanted = wanted;
            mast.Reason = reason;
            mast.Slots = slots;
            mast.Error = error;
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

    /// <summary>The aspect the bound mast wants while it is in step (held or not); otherwise, or if it wants none yet,
    /// its own book's stop aspect.</summary>
    private string SignalValue(string id) {
        if (!_masts.TryGetValue(id, out var other)) throw new InvalidOperationException($"'{id}' is not a signal");
        lock (_lock) {
            return (other.InStep ? other.Wanted : null) ?? other.Book?.StopAspect
                   ?? throw new InvalidOperationException($"signal '{id}' is not showing a known aspect and its system '{other.Config.System}' is not a rule book");
        }
    }

    /// <returns>The failure, or null when the mast was sent (or wants nothing).</returns>
    private async Task<Exception?> SendAsync(MastState mast, CancellationToken ct) {
        string aspect;
        bool held;
        SignalReason? reason;
        lock (_lock) {
            if (mast.Wanted == null) return null;
            (aspect, held, reason) = (mast.Wanted, mast.Held, mast.Reason);
        }

        try {
            await _setMast(mast.Config.Id, aspect, reason, held, ct).ConfigureAwait(false);
            lock (_lock) mast.Sent = (aspect, held);
            return null;
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            throw;
        } catch (Exception ex) {
            lock (_lock) mast.Sent = null;
            _logger.Warning(ex, "signal rules: can't set signal '{Mast}' to {Aspect}; will resend when its connection is back", mast.Config.Id, aspect);
            return ex;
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
