using System.Text.Json;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using DCCRailway.Client;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Service.Rules;
using DCCRailway.Controller.Connections.Programming;

namespace DCCRailway.Web.Test.Fakes;

/// <summary>
/// A railway for component tests. Reads come from <see cref="State"/>, which a test sets; each command and railway read
/// (every <c>Task</c>-returning member) is recorded in <see cref="Calls"/> by its member name, then waits on
/// <see cref="OnCall"/> when one is set, so a test can make it hang or throw. <see cref="Raise"/> hands an event to every
/// reader of <see cref="ReadEventsAsync"/> and returns once each has dealt with it.
/// </summary>
public sealed class FakeControl : IRailwayControl, IRailwayServer {
    /// <summary>The longest <see cref="Raise"/> waits for a reader to deal with an event.</summary>
    public static readonly TimeSpan RaiseTimeout = TimeSpan.FromSeconds(5);

    private readonly Lock _gate = new();
    private readonly List<(string Method, object?[] Args)> _calls = [];
    private Reader[] _readers = [];
    private RailwayConfig? _config;
    private IReadOnlyList<SignalExplanation>? _signals;
    private bool _disposed;
    private bool _stale;

    public FakeControl(RailwaySnapshot? state = null) => State = state ?? SnapshotOf();

    /// <summary>What <see cref="Snapshot"/> returns: set it to change the railway.</summary>
    public RailwaySnapshot State { get; set; }

    /// <summary>Called with the member's name by every recorded call, after it is recorded; its task is awaited before the call returns.</summary>
    public Func<string, Task>? OnCall { get; set; }

    /// <summary>The recorded calls, oldest first: the member's name and its arguments (without the token).</summary>
    public IReadOnlyList<(string Method, object?[] Args)> Calls {
        get { lock (_gate) return _calls.ToList(); }
    }

    /// <summary>How many readers of <see cref="ReadEventsAsync"/> there are now.</summary>
    public int Readers {
        get { lock (_gate) return _readers.Length; }
    }

    /// <summary>True once disposed.</summary>
    public bool Disposed {
        get { lock (_gate) return _disposed; }
    }

    /// <summary>What <see cref="EmergencyStopAllAsync"/> returns.</summary>
    public IReadOnlyList<CommandFailed> EmergencyStopFailures { get; set; } = [];

    /// <summary>What <see cref="EditAsync"/>, <see cref="RestartAsync"/> and <see cref="SaveAllAsync"/> return (applied, by default).</summary>
    public EditResult EditReply { get; set; } = new(true, [], []);

    /// <summary>What <see cref="RuleTableAsync"/> returns; when null it throws <see cref="UnknownEntityException"/>.</summary>
    public RuleTableResult? RuleTable { get; set; }

    /// <summary>What <see cref="RuleBookTextAsync"/> returns, by book name; a book not here is null.</summary>
    public Dictionary<string, string> RuleBooks { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What <see cref="SignalCatalogAsync"/> returns.</summary>
    public SignalCatalog Catalog { get; set; } = new([]);

    // ---- building a railway

    /// <summary>
    /// A snapshot of a railway with these items, every one configured and in the snapshot, with its state not known
    /// (connections <see cref="ConnectionState.Connected"/> with power not known). Sensors, blocks, signals and routes are
    /// empty: add them with <c>with</c>.
    /// </summary>
    public static RailwaySnapshot SnapshotOf(IReadOnlyList<ConnectionConfig>? connections = null, IReadOnlyList<LocoConfig>? locos = null,
                                             IReadOnlyList<TurnoutConfig>? turnouts = null, IReadOnlyList<LightConfig>? lights = null,
                                             string? defaultThrottleConnection = null) {
        connections ??= [];
        locos ??= [];
        turnouts ??= [];
        lights ??= [];
        var config = new ConfigSnapshot("test", defaultThrottleConnection, RailwayConfig.DefaultRouteStepMs, connections, locos, turnouts, lights,
            [], [], [], [], []);
        return new RailwaySnapshot(config,
            connections.Select(c => new ConnectionSnapshot(c.Id, c.Plugin, ConnectionState.Connected, null, null)).ToList(),
            locos.Select(l => new LocoSnapshot(l.Id, l.Connection ?? defaultThrottleConnection, l.Address, null, null, null)).ToList(),
            turnouts.Select(t => new TurnoutSnapshot(t.Id, t.Connection, t.Address, null, DCCTurnoutState.Unknown)).ToList(),
            lights.Select(l => new LightSnapshot(l.Id, l.Connection, l.Address, null)).ToList(),
            [], [], [], [], 1);
    }

    // ---- events

    /// <summary>
    /// Hands <paramref name="e"/> to every reader now reading, and returns once each has dealt with it (asked for the next
    /// event). With no reader it is dropped, as the real railway's would be.
    /// </summary>
    /// <remarks>It blocks the calling thread: when a reader runs on the caller's synchronisation context (a reader started
    /// inside a renderer's dispatcher, say) it could never deal with the event, so that throws instead: use <see cref="RaiseAsync"/>.</remarks>
    /// <exception cref="TimeoutException">a reader did not deal with it within <see cref="RaiseTimeout"/>.</exception>
    /// <exception cref="InvalidOperationException">called on the synchronisation context a reader runs on.</exception>
    public void Raise(RailwayEvent e) {
        ArgumentNullException.ThrowIfNull(e);
        if (SynchronizationContext.Current is { } here) {
            Reader[] readers;
            lock (_gate) readers = _readers;
            if (readers.Any(r => ReferenceEquals(r.Context, here))) {
                throw new InvalidOperationException(
                    "Raise blocks, and is called on the synchronisation context a reader of the events runs on, which could then never " +
                    "take the event: await RaiseAsync instead");
            }
        }
        RaiseAsync(e).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Hands <paramref name="e"/> to every reader now reading; completes once each has dealt with it (asked for the next
    /// event). With no reader it is dropped, as the real railway's would be. Safe on any synchronisation context.
    /// </summary>
    /// <exception cref="TimeoutException">a reader did not deal with it within <see cref="RaiseTimeout"/>.</exception>
    public Task RaiseAsync(RailwayEvent e) {
        ArgumentNullException.ThrowIfNull(e);
        if (e is ConnectionStateChanged { Connection: RailwayApiClient.ServerConnection } link) Stale = link.State != ConnectionState.Connected;
        Reader[] readers;
        lock (_gate) readers = _readers;
        var dealt = new List<Task>();
        foreach (var r in readers) {
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (r.Events.Writer.TryWrite((e, done))) dealt.Add(done.Task);
        }
        return Task.WhenAll(dealt).WaitAsync(RaiseTimeout);
    }

    /// <summary>Ends every reader's events: with <paramref name="error"/> thrown from the stream, or (null) as if it ended.</summary>
    public void EndEvents(Exception? error = null) {
        Reader[] readers;
        lock (_gate) readers = _readers;
        foreach (var r in readers) r.Events.Writer.TryComplete(error);
    }

    /// <summary>Subscribed before it returns, as the real controls are.</summary>
    /// <remarks>The reader is taken to run on the synchronisation context of this call (see <see cref="Raise"/>).</remarks>
    public IAsyncEnumerable<RailwayEvent> ReadEventsAsync(CancellationToken ct) {
        var reader = new Reader(SynchronizationContext.Current);
        lock (_gate) {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _readers = [.._readers, reader];
        }
        return ReadAsync(reader, ct);
    }

    private async IAsyncEnumerable<RailwayEvent> ReadAsync(Reader reader, [EnumeratorCancellation] CancellationToken ct) {
        try {
            await foreach (var (e, done) in reader.Events.Reader.ReadAllAsync(ct)) {
                reader.Pending = done;
                yield return e;
                // The reader is back for the next one: it has dealt with this.
                reader.Pending = null;
                done.TrySetResult();
            }
        } finally {
            lock (_gate) _readers = Array.FindAll(_readers, r => r != reader);
            reader.Events.Writer.TryComplete();
            reader.Pending?.TrySetResult();
            while (reader.Events.Reader.TryRead(out var left)) left.Done.TrySetResult();
        }
    }

    private sealed class Reader(SynchronizationContext? context) {
        public SynchronizationContext? Context { get; } = context;

        public Channel<(RailwayEvent Event, TaskCompletionSource Done)> Events { get; } =
            Channel.CreateUnbounded<(RailwayEvent, TaskCompletionSource)>(new UnboundedChannelOptions { SingleReader = true });

        public TaskCompletionSource? Pending { get; set; }
    }

    // ---- local reads (not recorded)

    /// <summary>The running config: the one set here, else the one in <see cref="State"/>.</summary>
    public RailwayConfig Config {
        get {
            lock (_gate) return _config ?? ConfigOf(State.Config);
        }
        set {
            lock (_gate) _config = value;
        }
    }

    /// <summary>When set, <see cref="Snapshot"/> throws it (as a client's mirror does before its first snapshot).</summary>
    public Exception? SnapshotError { get; set; }

    /// <summary>
    /// True while the snapshot is stale, as a client's mirror is while the server is unavailable: <see cref="Snapshot"/> then
    /// gives <see cref="State"/> with every state unknown, through a real <see cref="StateMirror"/>. <see cref="RaiseAsync"/> sets
    /// it as the real client does before announcing its own link: true for <see cref="RailwayApiClient.ServerConnection"/>
    /// going other than connected, false for it connecting again.
    /// </summary>
    public bool Stale {
        get { lock (_gate) return _stale; }
        set { lock (_gate) _stale = value; }
    }

    public RailwaySnapshot Snapshot() {
        if (SnapshotError is { } error) throw error;
        var state = State;
        if (!Stale) return state;
        var mirror = new StateMirror();
        mirror.Replace(state);
        mirror.MarkStale();
        return mirror.Snapshot();
    }

    /// <summary>The ones set here, else every mast in <see cref="State"/> as the client's mirror gives them.</summary>
    public IReadOnlyList<SignalExplanation> SignalList {
        get {
            lock (_gate) return _signals ?? State.Signals.Select(s => new SignalExplanation(s.Id, s.Wanted, s.Held, s.InStep, null, new Dictionary<string, string>())).ToList();
        }
        set {
            lock (_gate) _signals = value;
        }
    }

    public IReadOnlyList<SignalExplanation> Signals() => SignalList;

    public RouteState RouteStateOf(string route) =>
        State.Routes.FirstOrDefault(r => r.Id == route)?.State ?? throw new UnknownEntityException($"no route called '{route}'");

    public IReadOnlyList<string> ConnectionNames => State.Config.Connections.Select(c => c.Id).ToList();

    public bool HasSimulator => State.Config.Connections.Any(c => IsSimulator(c.Plugin));

    // ---- recorded calls

    public async Task<SignalExplanation> ExplainSignalAsync(string mast, CancellationToken ct) {
        await CallAsync(nameof(ExplainSignalAsync), mast);
        return SignalList.FirstOrDefault(s => s.Mast == mast) ?? throw new UnknownEntityException($"no signal called '{mast}'");
    }

    public async Task<RuleTableResult> RuleTableAsync(string book, string pattern, CancellationToken ct) {
        await CallAsync(nameof(RuleTableAsync), book, pattern);
        return RuleTable ?? throw new UnknownEntityException($"no rule book called '{book}'");
    }

    public async Task<string?> RuleBookTextAsync(string book, CancellationToken ct) {
        await CallAsync(nameof(RuleBookTextAsync), book);
        return RuleBooks.GetValueOrDefault(book);
    }

    public async Task<SignalCatalog> SignalCatalogAsync(CancellationToken ct) {
        await CallAsync(nameof(SignalCatalogAsync));
        return Catalog;
    }

    public Task SetPowerAsync(bool on, string? connection, CancellationToken ct) => CallAsync(nameof(SetPowerAsync), on, connection);

    public Task SetLocoSpeedAsync(string loco, int speed, DCCDirection? direction, CancellationToken ct) =>
        CallAsync(nameof(SetLocoSpeedAsync), loco, speed, direction);

    public Task SetLocoFunctionAsync(string loco, string function, bool on, CancellationToken ct) =>
        CallAsync(nameof(SetLocoFunctionAsync), loco, function, on);

    public Task StopLocoAsync(string loco, CancellationToken ct) => CallAsync(nameof(StopLocoAsync), loco);

    public async Task<IReadOnlyList<CommandFailed>> EmergencyStopAllAsync(bool cutPower, CancellationToken ct) {
        await CallAsync(nameof(EmergencyStopAllAsync), cutPower);
        return EmergencyStopFailures;
    }

    public Task SetTurnoutAsync(string turnout, DCCTurnoutState state, CancellationToken ct) => CallAsync(nameof(SetTurnoutAsync), turnout, state);

    public Task SetLightAsync(string light, bool on, CancellationToken ct) => CallAsync(nameof(SetLightAsync), light, on);

    /// <summary>Records the call, then raises <see cref="BlockTagChanged"/> with the trimmed tag (null when blank) and returns it.</summary>
    public async Task<string?> SetBlockTagAsync(string block, string? tag, CancellationToken ct) {
        await CallAsync(nameof(SetBlockTagAsync), block, tag);
        var trimmed = string.IsNullOrWhiteSpace(tag) ? null : tag.Trim();
        await RaiseAsync(new BlockTagChanged(block, trimmed));
        return trimmed;
    }

    public Task SetSignalAsync(string mast, string aspect, CancellationToken ct) => CallAsync(nameof(SetSignalAsync), mast, aspect);

    public Task ReleaseSignalAsync(string mast, CancellationToken ct) => CallAsync(nameof(ReleaseSignalAsync), mast);

    public Task SetRawAspectAsync(string target, byte aspect, CancellationToken ct) => CallAsync(nameof(SetRawAspectAsync), target, aspect);

    public Task SetRouteAsync(string route, CancellationToken ct) => CallAsync(nameof(SetRouteAsync), route);

    public Task TurnTurntableAsync(string turntable, int bay, CancellationToken ct) => CallAsync(nameof(TurnTurntableAsync), turntable, bay);

    public Task ResetTurnoutsAsync(string? connection, CancellationToken ct) {
        ResetToken = ct;
        return CallAsync(nameof(ResetTurnoutsAsync), connection);
    }

    /// <summary>The token the last <see cref="ResetTurnoutsAsync"/> was given.</summary>
    public CancellationToken ResetToken { get; private set; }

    public Task SetSimBlockAsync(string block, bool occupied, CancellationToken ct) => CallAsync(nameof(SetSimBlockAsync), block, occupied);

    /// <summary>Returns <paramref name="connection"/>, else the first simulator connection in <see cref="State"/>, else "".</summary>
    public async Task<string> SetSimSensorAsync(string sensor, string? connection, bool on, CancellationToken ct) {
        await CallAsync(nameof(SetSimSensorAsync), sensor, connection, on);
        return connection ?? State.Config.Connections.FirstOrDefault(c => IsSimulator(c.Plugin))?.Id ?? "";
    }

    public Task InjectFaultAsync(string connection, string reason, CancellationToken ct) => CallAsync(nameof(InjectFaultAsync), connection, reason);

    public async Task<EditResult> EditAsync(IReadOnlyList<ConfigEdit> edits, CancellationToken ct) {
        await CallAsync(nameof(EditAsync), edits);
        return EditReply;
    }

    public async Task<EditResult> RestartAsync(CancellationToken ct) {
        await CallAsync(nameof(RestartAsync));
        return EditReply;
    }

    public async Task<EditResult> SaveAllAsync(CancellationToken ct) {
        await CallAsync(nameof(SaveAllAsync));
        return EditReply;
    }

    // ---- the server's own (IRailwayServer)

    /// <summary>What <see cref="EventHistoryAsync"/> returns.</summary>
    public EventHistory History { get; set; } = new(0, 0, false, []);

    /// <summary>What <see cref="SerialPortsAsync"/> returns.</summary>
    public IReadOnlyList<string> Ports { get; set; } = [];

    /// <summary>What <see cref="PluginsAsync"/> returns: the simulator and an NCE cab, by default.</summary>
    public IReadOnlyList<PluginDescription> PluginList { get; set; } = [
        new("NCEPowerCab", ["PowerCab"], ["NCEUSBSerial", "NCESerial"], ["power", "throttle", "turnout", "light", "signal", "sensor"], false),
        new("Simulator", ["Virtual"], [], ["power", "throttle", "turnout", "light", "signal", "sensor"], true)
    ];

    // ---- decoder programming (the Decoder settings page)

    /// <summary>The decoder on the programming track: reads answer from it, writes go into it; null: no decoder there.</summary>
    public Dictionary<int, byte>? ProgrammingDecoder { get; set; } = new();

    /// <summary>Why a CV fails to read or write (null: it works).</summary>
    public Func<int, string?>? CvFails { get; set; }

    /// <summary>Thrown by the three CV calls when set (the server refused: a 409 or 503 as the client throws it).</summary>
    public Exception? ProgrammingRefused { get; set; }

    /// <summary>When set, each CV read waits for it.</summary>
    public TaskCompletionSource? HoldReads { get; set; }

    /// <summary>The writes made on the layout, oldest first.</summary>
    public List<(string Loco, IReadOnlyList<CvValue> Writes)> MainWrites { get; } = [];

    /// <summary>What <see cref="DecodersAsync"/> lists (filtered by manufacturer and version when asked).</summary>
    public DecodersReply DecodersReply { get; set; } = new("/decoders", null, []);

    /// <summary>The definitions <see cref="DecoderDefinitionAsync"/> answers, by id.</summary>
    public Dictionary<string, DecoderDefinition> Definitions { get; } = [];

    /// <summary>The saved copies, any loco.</summary>
    public List<CvSnapshot> Snapshots { get; } = [];

    public const string NoDecoder = "no decoder on the programming track";

    private CvResult Answer(int cv, byte? write) {
        if (CvFails?.Invoke(cv) is { } reason) return new CvResult(cv, null, reason);
        lock (_gate) {
            if (ProgrammingDecoder is not { } decoder) return new CvResult(cv, null, NoDecoder);
            if (write is { } w) decoder[cv] = w;
            return new CvResult(cv, decoder.GetValueOrDefault(cv), null);
        }
    }

    public async Task<CvReply> ReadCvsAsync(IReadOnlyList<int> cvs, string? connection, CancellationToken ct) {
        await CallAsync(nameof(ReadCvsAsync), cvs.ToList(), connection);
        if (ProgrammingRefused is { } refused) throw refused;
        if (HoldReads is { } hold) await hold.Task.WaitAsync(ct);
        return new CvReply("sim", cvs.Select(cv => Answer(cv, null)).ToList());
    }

    public async Task<CvReply> WriteCvsAsync(IReadOnlyList<CvValue> writes, string? connection, CancellationToken ct) {
        await CallAsync(nameof(WriteCvsAsync), writes.ToList(), connection);
        if (ProgrammingRefused is { } refused) throw refused;
        return new CvReply("sim", writes.Select(w => Answer(w.Cv, w.Value)).ToList());
    }

    public async Task<CvMainReply> WriteCvsOnMainAsync(string loco, IReadOnlyList<CvValue> writes, CancellationToken ct) {
        await CallAsync(nameof(WriteCvsOnMainAsync), loco, writes.ToList());
        if (ProgrammingRefused is { } refused) throw refused;
        lock (_gate) MainWrites.Add((loco, writes.ToList()));
        return new CvMainReply(loco, writes.Select(w => CvFails?.Invoke(w.Cv) is { } reason ? new CvResult(w.Cv, null, reason) : new CvResult(w.Cv, w.Value, null)).ToList());
    }

    public async Task<DecodersReply> DecodersAsync(int? manufacturer, int? version, CancellationToken ct) {
        await CallAsync(nameof(DecodersAsync), manufacturer, version);
        if (manufacturer is not { } m) return DecodersReply;
        return DecodersReply with {
            Decoders = DecodersReply.Decoders.Where(d => d.ManufacturerId == m
                && (version is not { } v || ((d.LowVersion is null || d.LowVersion <= v) && (d.HighVersion is null || v <= d.HighVersion)))).ToList()
        };
    }

    public async Task<DecoderDefinition> DecoderDefinitionAsync(string id, CancellationToken ct) {
        await CallAsync(nameof(DecoderDefinitionAsync), id);
        return Definitions.TryGetValue(id, out var d) ? d : throw new UnknownEntityException($"no decoder '{id}'");
    }

    public async Task<IReadOnlyList<CvSnapshotSummary>> CvSnapshotsAsync(string loco, CancellationToken ct) {
        await ServerCallAsync(nameof(CvSnapshotsAsync), loco);
        lock (_gate) return Snapshots.Where(c => c.Loco == loco).OrderByDescending(c => c.SavedAt)
                                     .Select(c => new CvSnapshotSummary(c.Name, c.SavedAt, c.Decoder, c.Note, c.Cvs.Count)).ToList();
    }

    public async Task<CvSnapshot> CvSnapshotAsync(string loco, string name, CancellationToken ct) {
        await CallAsync(nameof(CvSnapshotAsync), loco, name);
        lock (_gate) return Snapshots.FirstOrDefault(c => c.Loco == loco && c.Name == name) ?? throw new UnknownEntityException($"no saved copy '{name}'");
    }

    public async Task<CvSnapshot> SaveCvSnapshotAsync(string loco, CvSnapshotRequest request, CancellationToken ct) {
        await ServerCallAsync(nameof(SaveCvSnapshotAsync), loco, request);
        var when = DateTimeOffset.UtcNow;
        var copy = new CvSnapshot($"{loco}-{when:yyyyMMdd-HHmmssfff}", loco, 3, when, request.Decoder, request.Note, request.Cvs);
        lock (_gate) Snapshots.Add(copy);
        return copy;
    }

    public async Task DeleteCvSnapshotAsync(string loco, string name, CancellationToken ct) {
        await ServerCallAsync(nameof(DeleteCvSnapshotAsync), loco, name);
        lock (_gate) Snapshots.RemoveAll(c => c.Loco == loco && c.Name == name);
    }

    /// <summary>What <see cref="PluginCallAsync"/> returns (after <see cref="ServerError"/>, which it throws when set).</summary>
    public JsonElement PluginReply { get; set; }

    public async Task<JsonElement> PluginCallAsync(HttpMethod method, string path, object? body, CancellationToken ct) {
        await ServerCallAsync(nameof(PluginCallAsync), method, path, body);
        return PluginReply;
    }

    /// <summary>What <see cref="TestConnectionAsync"/> returns.</summary>
    public ConnectionTestReply TestReply { get; set; } = new(true, "Connected in 5 ms", 5);

    /// <summary>What <see cref="LayoutsAsync"/> returns.</summary>
    public LayoutsReply LayoutList { get; set; } = new(false, "layout", [new LayoutInfo("layout", "test", null, true, null, true)]);

    /// <summary>What <see cref="CreateLayoutAsync"/> throws, when set; else it returns the new layout as listed.</summary>
    public Exception? CreateLayoutError { get; set; }

    /// <summary>When set, what a server call throws (after recording the call).</summary>
    public Exception? ServerError { get; set; }

    /// <summary>When set, what <see cref="EventHistoryAsync"/> returns for a since and limit (else <see cref="History"/>).</summary>
    public Func<long?, int, EventHistory>? HistoryFor { get; set; }

    public async Task<EventHistory> EventHistoryAsync(long? since, int limit, CancellationToken ct) {
        await ServerCallAsync(nameof(EventHistoryAsync), since, limit);
        return HistoryFor is { } answer ? answer(since, limit) : History;
    }

    /// <summary>What <see cref="SettingsAsync"/> returns; when null, the settings <see cref="State"/>'s config has, with no port.</summary>
    public SettingsBody? Settings { get; set; }

    public async Task<SettingsBody> SettingsAsync(CancellationToken ct) {
        await ServerCallAsync(nameof(SettingsAsync));
        var c = State.Config;
        return Settings ?? new SettingsBody(c.Name, c.DefaultThrottleConnection, c.RouteStepMs);
    }

    /// <summary>When set, what <see cref="SerialPortsAsync"/> throws.</summary>
    public Exception? PortsError { get; set; }

    public async Task<IReadOnlyList<string>> SerialPortsAsync(CancellationToken ct) {
        await ServerCallAsync(nameof(SerialPortsAsync));
        if (PortsError is { } error) throw error;
        return Ports;
    }

    public async Task<IReadOnlyList<PluginDescription>> PluginsAsync(CancellationToken ct) {
        await ServerCallAsync(nameof(PluginsAsync));
        return PluginList;
    }

    public async Task<ConnectionTestReply> TestConnectionAsync(ConnectionConfig connection, CancellationToken ct) {
        await ServerCallAsync(nameof(TestConnectionAsync), connection);
        return TestReply;
    }

    /// <summary>What <see cref="LocoImageAsync"/> returns.</summary>
    public byte[]? LocoImage { get; set; }

    public async Task<byte[]?> LocoImageAsync(string loco, CancellationToken ct) {
        await CallAsync(nameof(LocoImageAsync), loco);
        return LocoImage;
    }

    public async Task<LocoImageReply> SetLocoImageAsync(string loco, byte[] bytes, string contentType, CancellationToken ct) {
        await ServerCallAsync(nameof(SetLocoImageAsync), loco, bytes, contentType);
        return new LocoImageReply(loco, $"images/locos/{loco}-00000000.png");
    }

    public async Task<LocoImageReply> RemoveLocoImageAsync(string loco, CancellationToken ct) {
        await ServerCallAsync(nameof(RemoveLocoImageAsync), loco);
        return new LocoImageReply(loco, null);
    }

    /// <summary>What <see cref="StockImageAsync"/> returns.</summary>
    public byte[]? StockImage { get; set; }

    public async Task<byte[]?> StockImageAsync(string stock, CancellationToken ct) {
        await CallAsync(nameof(StockImageAsync), stock);
        return StockImage;
    }

    public async Task<StockImageReply> SetStockImageAsync(string stock, byte[] bytes, string contentType, CancellationToken ct) {
        await ServerCallAsync(nameof(SetStockImageAsync), stock, bytes, contentType);
        return new StockImageReply(stock, $"images/stock/{stock}-00000000.png");
    }

    public async Task<StockImageReply> RemoveStockImageAsync(string stock, CancellationToken ct) {
        await ServerCallAsync(nameof(RemoveStockImageAsync), stock);
        return new StockImageReply(stock, null);
    }

    public async Task<LayoutsReply> LayoutsAsync(CancellationToken ct) {
        await ServerCallAsync(nameof(LayoutsAsync));
        return LayoutList;
    }

    public async Task<LayoutInfo> CreateLayoutAsync(NewLayoutRequest request, CancellationToken ct) {
        await ServerCallAsync(nameof(CreateLayoutAsync), request);
        if (CreateLayoutError is { } error) throw error;
        return new LayoutInfo(request.Folder, request.Name, DateTimeOffset.UnixEpoch, true, null, false);
    }

    public async Task<EditResult> SwitchLayoutAsync(string folder, CancellationToken ct) {
        await ServerCallAsync(nameof(SwitchLayoutAsync), folder);
        return EditReply;
    }

    // ---- throttle sessions: kept in Throttles and in State's snapshot, each change raised as the server raises it

    /// <summary>The open sessions, in the order opened.</summary>
    public IReadOnlyList<ThrottleSessionSnapshot> Throttles {
        get { lock (_gate) return _throttles; }
    }

    private IReadOnlyList<ThrottleSessionSnapshot> _throttles = [];
    private int _nextSession;

    /// <summary>Called with each session call's name and arguments, after it is recorded and before it acts: a test can make it throw.</summary>
    public Func<string, object?[], Task>? OnThrottle { get; set; }

    public async Task<ThrottleSessionReply> OpenThrottleAsync(string name, CancellationToken ct) {
        await ThrottleCallAsync(nameof(OpenThrottleAsync), name);
        var id = Interlocked.Increment(ref _nextSession).ToString("x32", System.Globalization.CultureInfo.InvariantCulture);
        await ChangeSessionAsync(new ThrottleSessionSnapshot(id, name, []), open: true, ThrottleSessionChanged.Opened);
        return new ThrottleSessionReply(id, name, 1000, 3000);
    }

    public async Task<bool> ThrottleHeartbeatAsync(string session, CancellationToken ct) {
        await ThrottleCallAsync(nameof(ThrottleHeartbeatAsync), session);
        lock (_gate) {
            if (_endedSessions.Contains(session)) throw Ended(session);
        }
        return Throttles.Any(t => t.Session == session);
    }

    public async Task EndThrottleAsync(string session, CancellationToken ct) {
        await ThrottleCallAsync(nameof(EndThrottleAsync), session);
        var ended = SessionOf(session);
        lock (_gate) _endedSessions.Add(session);
        await ChangeSessionAsync(ended, open: false, ThrottleSessionChanged.Ended);
        if (!EchoThrottleCommands) return;
        foreach (var loco in ended.Locos.Where(l => !Throttles.Any(t => t.Locos.Contains(l)))) await EchoLocoAsync(loco, 0, null, null);
    }

    /// <summary>When set, taking a loco never answers (a throttle stays "taking up" its loco).</summary>
    public bool HoldTakes { get; set; }

    public async Task<ThrottleSessionSnapshot> TakeLocoAsync(string session, string loco, CancellationToken ct) {
        await ThrottleCallAsync(nameof(TakeLocoAsync), session, loco);
        if (HoldTakes) await Task.Delay(Timeout.Infinite, ct);
        var s = SessionOf(session);
        if (State.Config.Locos.All(l => l.Id != loco)) throw new UnknownEntityException($"no loco called '{loco}'");
        var next = s.Locos.Contains(loco) ? s : s with { Locos = [..s.Locos, loco] };
        await ChangeSessionAsync(next, open: true, null);
        return next;
    }

    public async Task<ThrottleSessionSnapshot> ReleaseLocoAsync(string session, string loco, CancellationToken ct) {
        await ThrottleCallAsync(nameof(ReleaseLocoAsync), session, loco);
        var next = SessionOf(session) is var s && s.Locos.Contains(loco) ? s with { Locos = s.Locos.Where(l => l != loco).ToList() } : SessionOf(session);
        await ChangeSessionAsync(next, open: true, null);
        if (EchoThrottleCommands && !Throttles.Any(t => t.Locos.Contains(loco))) await EchoLocoAsync(loco, 0, null, null);
        return next;
    }

    public async Task ThrottleDriveAsync(string session, string loco, int speed, string? direction, int momentum, string brake, CancellationToken ct) {
        await ThrottleCallAsync(nameof(ThrottleDriveAsync), session, loco, speed, direction, momentum, brake);
        NotEnded(session);
    }

    public async Task ThrottleSpeedAsync(string session, string loco, int speed, string? direction, CancellationToken ct) {
        await ThrottleCallAsync(nameof(ThrottleSpeedAsync), session, loco, speed, direction);
        NotEnded(session);
        if (EchoThrottleCommands) {
            await EchoLocoAsync(Held(session, loco), speed,
                direction switch { "fwd" => DCCDirection.Forward, "rev" => DCCDirection.Reverse, _ => null }, null);
        }
    }

    public async Task ThrottleFunctionAsync(string session, string loco, int function, bool on, CancellationToken ct) {
        await ThrottleCallAsync(nameof(ThrottleFunctionAsync), session, loco, function, on);
        NotEnded(session);
        if (EchoThrottleCommands) await EchoLocoAsync(Held(session, loco), null, null, (function, on));
    }

    public async Task ThrottleStopAsync(string session, string loco, CancellationToken ct) {
        await ThrottleCallAsync(nameof(ThrottleStopAsync), session, loco);
        NotEnded(session);
        if (EchoThrottleCommands) await EchoLocoAsync(Held(session, loco), 0, null, null);
    }

    /// <summary>
    /// When set, the session commands act as the server's do: speed, function and stop change <see cref="State"/>'s loco and raise
    /// its <see cref="LocoStateChanged"/>; a command for a loco the session does not hold is refused; a release or end stops a loco
    /// no other session holds.
    /// </summary>
    public bool EchoThrottleCommands { get; set; }

    /// <summary>Forgets every session without a word, as the server does when they lapse: the next beat for one is false.</summary>
    public void DropSessions() {
        lock (_gate) {
            _throttles = [];
            State = State with { Throttles = null };
        }
    }

    private string Held(string session, string loco) =>
        SessionOf(session).Locos.Contains(loco) ? loco : throw new InvalidOperationException($"throttle '{SessionOf(session).Name}' does not hold loco '{loco}'; take it first");

    /// <summary>Sets the loco's state in <see cref="State"/> (null: as it is) and raises the event the server would.</summary>
    private Task EchoLocoAsync(string loco, int? speed, DCCDirection? direction, (int Number, bool On)? function) {
        LocoStateChanged e;
        lock (_gate) {
            var config = State.Config.Locos.Single(l => l.Id == loco);
            var now = State.Locos.Single(l => l.Id == loco);
            var functions = new Dictionary<int, bool>(now.Functions ?? new Dictionary<int, bool>());
            if (function is { } f) functions[f.Number] = f.On;
            var next = now with { Speed = speed ?? now.Speed ?? 0, Direction = direction ?? now.Direction ?? DCCDirection.Forward, Functions = functions };
            State = State with { Locos = State.Locos.Select(l => l.Id == loco ? next : l).ToList() };
            e = new LocoStateChanged(next.Connection!, config.DccAddress(), next.Speed!.Value, next.Direction!.Value, functions, LocoStateSource.Commanded);
        }
        return RaiseAsync(e);
    }

    /// <summary>What <see cref="ProposeImportAsync"/> answers (an empty proposal by default), unless <see cref="ProposalError"/> is set.</summary>
    public ImportProposal Proposal { get; set; } = new("dcc-panel", [], 0, [], []);

    /// <summary>When set, <see cref="ProposeImportAsync"/> throws <see cref="InvalidOperationException"/> with this text.</summary>
    public string? ProposalError { get; set; }

    /// <summary>The last <see cref="ProposeImportAsync"/> call: the format, the file and the connection.</summary>
    public (string Format, byte[] File, string? Connection)? LastImport { get; private set; }

    public Task<ImportProposal> ProposeImportAsync(string format, byte[] file, string? connection, CancellationToken ct) {
        LastImport = (format, file, connection);
        return ProposalError is { } error ? Task.FromException<ImportProposal>(new InvalidOperationException(error)) : Task.FromResult(Proposal);
    }

    /// <summary>What <see cref="ExportConfigAsync"/> answers.</summary>
    public (string FileName, byte[] Bytes) Export { get; set; } = ("layout-20261218-1200.zip", [80, 75, 5, 6]);

    /// <summary>When set, <see cref="ExportConfigAsync"/> throws <see cref="InvalidOperationException"/> with this text.</summary>
    public string? ExportError { get; set; }

    public Task<(string FileName, byte[] Bytes)> ExportConfigAsync(CancellationToken ct) =>
        ExportError is { } error ? Task.FromException<(string, byte[])>(new InvalidOperationException(error)) : Task.FromResult(Export);

    /// <summary>What <see cref="ServerAddressesAsync"/> answers: by default one address on a home network for each port, no throttle token.</summary>
    public ServerAddressesReply Addresses { get; set; } = new(["http://192.168.1.20:8080/"], ["http://192.168.1.20:8081/"], null);

    public async Task<ServerAddressesReply> ServerAddressesAsync(CancellationToken ct) {
        await ThrottleCallAsync(nameof(ServerAddressesAsync));
        return Addresses;
    }

    public async Task<IReadOnlyList<ThrottleSessionSnapshot>> ThrottlesAsync(CancellationToken ct) {
        await ThrottleCallAsync(nameof(ThrottlesAsync));
        return Throttles;
    }

    private async Task ThrottleCallAsync(string method, params object?[] args) {
        await ServerCallAsync(method, args);
        if (OnThrottle is { } hook) await hook(method, args);
    }

    /// <summary>The open session <paramref name="session"/>; else what the server says for one it does not have.</summary>
    private ThrottleSessionSnapshot SessionOf(string session) {
        lock (_gate) {
            if (_endedSessions.Contains(session)) throw Ended(session);
        }
        return Throttles.FirstOrDefault(t => t.Session == session) ?? throw new UnknownEntityException($"no throttle session '{session}'; open a new one");
    }

    // Sessions ended (not lapsed or dropped), as the server remembers them: a beat or command for one is "was ended". Under _gate.
    private readonly HashSet<string> _endedSessions = new(StringComparer.Ordinal);

    /// <summary>Throws as the server does for a session that was ended.</summary>
    private void NotEnded(string session) {
        lock (_gate) {
            if (_endedSessions.Contains(session)) throw Ended(session);
        }
    }

    private static ThrottleEndedException Ended(string session) => new($"throttle session '{session}' was ended; open a new one to drive again");

    private Task ChangeSessionAsync(ThrottleSessionSnapshot s, bool open, string? reason) {
        lock (_gate) {
            var others = _throttles.Where(t => t.Session != s.Session);
            _throttles = (open ? others.Append(s) : others).ToList();
            State = State with { Throttles = _throttles.Count == 0 ? null : _throttles };
        }
        return RaiseAsync(new ThrottleSessionChanged(s.Session, s.Name, s.Locos, open) { Reason = reason });
    }

    private async Task ServerCallAsync(string method, params object?[] args) {
        await CallAsync(method, args);
        if (ServerError is { } error) throw error;
    }

    /// <summary>Ends every reader's events, as a disposed control's end.</summary>
    public ValueTask DisposeAsync() {
        lock (_gate) _disposed = true;
        EndEvents();
        return ValueTask.CompletedTask;
    }

    private async Task CallAsync(string method, params object?[] args) {
        lock (_gate) _calls.Add((method, args));
        if (OnCall is { } onCall) await onCall(method);
    }

    private static bool IsSimulator(string plugin) => string.Equals(plugin, "Simulator", StringComparison.OrdinalIgnoreCase);

    private static RailwayConfig ConfigOf(ConfigSnapshot c) => new() {
        Name = c.Name,
        DefaultThrottleConnection = c.DefaultThrottleConnection,
        RouteStepMs = c.RouteStepMs,
        Connections = c.Connections,
        Locos = c.Locos,
        Turnouts = c.Turnouts,
        Lights = c.Lights,
        Sensors = c.Sensors,
        Blocks = c.Blocks,
        SignalSystems = c.SignalSystems,
        Signals = c.Signals,
        Routes = c.Routes
    };
}
